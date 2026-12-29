// A finished or stopped screen test leaves nothing running (scripts/lib/own-session.sh).
//
//   node --test scripts/__tests__/own-session.test.mjs
//
// Each test starts one of the scripts that make a private bus on an Xvfb of its own, with a stand-in for the app and a
// made-up service for the bus to start (the bus is given no other, so none of the desktop's helpers is started). The
// service is a program that outlives its bus, as KDE's helpers and the portals do; a second one leaves the session too.
//
// Nothing waits on time. A service says that it is up, and the run is held, over named pipes. The end of a run is the
// "close" of the script's output: it comes when the last process that holds the output has ended, and every process of a
// run holds it. HANG_MS only turns a run that never ends into a failure. What is left is then looked for by a value in
// the environment that is this test's alone, and stopped, so that a red test leaves nothing behind either.
//
// Needs what run-headless.sh needs (xvfb-run, dbus-run-session, xwd, ffmpeg), python3 and dbus-send.

import test from 'node:test';
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { chmodSync, closeSync, mkdirSync, mkdtempSync, openSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { readFile, writeFile } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const RUN_HEADLESS = path.join(ROOT, 'scripts', 'fidelity', 'run-headless.sh');
const PRIVATE_DISPLAY = path.join(ROOT, 'scripts', 'fidelity', 'private-display.sh');
const HANG_MS = 60_000;
const NAMES = ['org.saffron.test.Stays', 'org.saffron.test.Leaves'];

// Asks the bus for both services, waits until each has said that it is up, says so to the test, and holds the run.
const DRIVE = `
for NAME in ${NAMES.join(' ')}; do
  dbus-send --session --type=method_call --dest=org.freedesktop.DBus /org/freedesktop/DBus org.freedesktop.DBus.StartServiceByName string:$NAME uint32:0
  read -r _ < "$T/started" || exit 1
done
echo up > "$T/up"
read -r ANSWER < "$T/go"
echo driven
exit "$ANSWER"`;

function executable(file, text) {
  writeFileSync(file, `#!/bin/bash\n${text}\n`);
  chmodSync(file, 0o755);
}

function inTheRun(tag) {
  const found = [];
  for (const pid of readdirSync('/proc').filter((name) => /^\d+$/.test(name))) {
    try {
      if (readFileSync(`/proc/${pid}/environ`, 'latin1').split('\0').includes(`SAFFRON_TEST_RUN=${tag}`)) {
        found.push({ pid: Number(pid), command: readFileSync(`/proc/${pid}/cmdline`, 'latin1').replaceAll('\0', ' ').trim() });
      }
    } catch {
      // Another user's, or gone since the listing.
    }
  }
  return found;
}

async function within(promise, what) {
  let timer;
  const hang = new Promise((_, reject) => {
    timer = setTimeout(() => reject(new Error(`${what} did not happen in ${HANG_MS} ms`)), HANG_MS);
  });
  try {
    return await Promise.race([promise, hang]);
  } finally {
    clearTimeout(timer);
  }
}

// Starts a script, waits until both services are up in its run, and hands the run to the test.
async function withRun(script, use) {
  const folder = mkdtempSync(path.join(os.tmpdir(), 'saffron-own-'));
  const tag = randomUUID();
  const file = (...names) => path.join(folder, ...names);
  mkdirSync(file('share', 'dbus-1', 'services'), { recursive: true });
  for (const pipe of ['started', 'up', 'go']) {
    assert.equal(spawnSync('mkfifo', [file(pipe)]).status, 0);
  }
  // SIGTERM ends the first one; the second has left the session and takes no notice of SIGTERM.
  executable(file('stays'), `echo up > "${file('started')}"\nexec sleep infinity`);
  executable(file('leaves'), `trap '' TERM\necho up > "${file('started')}"\nexec setsid sleep infinity`);
  executable(file('app'), 'while [ $# -gt 0 ]; do if [ "$1" = --fidelity-out ]; then : > "$2/ready"; fi; shift; done\nexec sleep infinity');
  executable(file('drive'), DRIVE);
  for (const [name, program] of [[NAMES[0], 'stays'], [NAMES[1], 'leaves']]) {
    writeFileSync(file('share', 'dbus-1', 'services', `${name}.service`), `[D-BUS Service]\nName=${name}\nExec=${file(program)}\n`);
  }

  // The desktop's own program of the same name: it is nobody's to stop but this test's.
  const bystander = spawn(file('stays'), [], { stdio: 'ignore', env: { PATH: process.env.PATH } });
  await within(readFile(file('started')), 'the start of the bystander');

  const env = {
    ...process.env, T: folder, SAFFRON_TEST_RUN: tag, XDG_DATA_DIRS: file('share'), XDG_DATA_HOME: file('none'),
    SAFFRON_APP: file('app'), PRIVATE_HOME: '1', AFTER_READY: file('drive'),
  };
  delete env.SAFFRON_FIDELITY_INNER;
  const outer = script === RUN_HEADLESS
    ? spawn(script, [file('out')], { env, stdio: ['ignore', 'pipe', 'pipe'] })
    : spawn(script, [file('drive')], { env, stdio: ['ignore', 'pipe', 'pipe'] });
  let output = '';
  let errors = ''; // the bus's own lines too, so no test compares them
  outer.stdout.on('data', (data) => { output += data; });
  outer.stderr.on('data', (data) => { errors += data; });
  const closed = new Promise((resolve) => { outer.on('close', (code, signal) => resolve({ code, signal })); });
  try {
    await within(Promise.race([
      readFile(file('up')),
      closed.then(() => { throw new Error(`the run ended before its services were up: ${output}${errors}`); }),
    ]), 'the start of the services');
    const running = inTheRun(tag);
    // The run is what it is meant to be, so an empty list afterwards says something.
    assert.equal(running.filter((process) => process.command === 'sleep infinity').length, script === RUN_HEADLESS ? 3 : 2);
    assert.ok(running.some((process) => process.command.startsWith('Xvfb ')));
    await use({
      stop: (signal) => outer.kill(signal),
      answer: (status) => writeFile(file('go'), `${status}\n`),
      end: () => within(closed, 'the end of everything the run started'),
      left: () => inTheRun(tag),
      output: () => output,
    });
    assert.equal(bystander.exitCode ?? bystander.signalCode, null, 'a program outside the run was stopped');
  } finally {
    for (const { pid } of inTheRun(tag)) {
      try { process.kill(pid, 'SIGKILL'); } catch { /* gone since the listing */ }
    }
    bystander.kill('SIGKILL');
    // A red test may still be reading or writing a pipe, which would hold node: both ends are opened once and let go of.
    for (const pipe of ['started', 'up', 'go']) {
      closeSync(openSync(file(pipe), 'r+'));
    }
    rmSync(folder, { recursive: true, force: true });
  }
}

for (const [name, script] of [['run-headless.sh', RUN_HEADLESS], ['private-display.sh', PRIVATE_DISPLAY]]) {
  test(`${name}: a run that ends by itself leaves nothing, and its status and output are the command's`, async () => {
    await withRun(script, async (run) => {
      await run.answer(script === RUN_HEADLESS ? 0 : 7);
      assert.deepEqual(await run.end(), { code: script === RUN_HEADLESS ? 0 : 7, signal: null });
      assert.deepEqual(run.left(), []);
      assert.equal(run.output(), 'driven\n');
    });
  });

  for (const signal of ['SIGTERM', 'SIGINT', 'SIGHUP', 'SIGKILL']) {
    test(`${name}: stopped by ${signal}, it leaves nothing`, async () => {
      await withRun(script, async (run) => {
        run.stop(signal);
        assert.deepEqual(await run.end(), { code: null, signal });
        assert.deepEqual(run.left(), []);
      });
    });
  }
}

test('run-headless.sh: a run that fails says so with its status', async () => {
  await withRun(RUN_HEADLESS, async (run) => {
    await run.answer(1);
    assert.deepEqual(await run.end(), { code: 1, signal: null });
    assert.deepEqual(run.left(), []);
  });
});
