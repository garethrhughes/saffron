// A finished or stopped screen test leaves nothing running (scripts/lib/own-session.sh).
//
//   node --test scripts/__tests__/own-session.test.mjs
//
// Each test starts one of the scripts that make a private bus on an Xvfb of its own, with a stand-in for the app and a
// made-up service for the bus to start (the bus is given no other, so none of the desktop's helpers is started). The
// service is a program that outlives its bus, as KDE's helpers and the portals do; a second one leaves the session too.
// The run also starts a program in a session of its own and forgets it, as Saffron would leak one.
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
import { chmodSync, closeSync, existsSync, mkdirSync, mkdtempSync, openSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { readFile, writeFile } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const RUN_HEADLESS = path.join(ROOT, 'scripts', 'fidelity', 'run-headless.sh');
const OWN_SESSION = path.join(ROOT, 'scripts', 'lib', 'own-session.sh');
const PRIVATE_DISPLAY = path.join(ROOT, 'scripts', 'fidelity', 'private-display.sh');
const HANG_MS = 60_000;
const NAMES = ['org.saffron.test.Stays', 'org.saffron.test.Leaves'];

// Asks the bus for both services, waits until each has said that it is up, says so to the test, and holds the run.
// The pipe is held open for reading and writing, so a reader can't meet the end that the writer before it left.
const DRIVE = `
exec 3<> "$T/started"
for NAME in ${NAMES.join(' ')}; do
  dbus-send --session --type=method_call --dest=org.freedesktop.DBus /org/freedesktop/DBus org.freedesktop.DBus.StartServiceByName string:$NAME uint32:0
  read -r -u 3 _ || exit 1
done
(cd "$T/leaked in" && setsid bash -c 'echo up > "$T/started"; sleep 86398; :') > /dev/null 2>&1 3>&- &
read -r -u 3 _ || exit 1
printf '%s' "\${MSBUILDDISABLENODEREUSE:-} \${UseSharedCompilation:-}" > "$T/build"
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

// The bus says on its stderr what it starts. Only whole lines of its own are left out.
function withoutTheBus(text) {
  return text.replace(/^dbus-daemon\[\d+\]:.*\n/gm, '');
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
async function withRun(script, use, wrap = null) {
  const folder = mkdtempSync(path.join(os.tmpdir(), 'saffron-own-'));
  const tag = randomUUID();
  const file = (...names) => path.join(folder, ...names);
  mkdirSync(file('share', 'dbus-1', 'services'), { recursive: true });
  mkdirSync(file('leaked in'));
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
  const command = [script, script === RUN_HEADLESS ? file('out') : file('drive')];
  const [program, ...rest] = wrap === null ? command : ['bash', '-c', wrap, 'caller', ...command];
  const outer = spawn(program, rest, { env, stdio: ['ignore', 'pipe', 'pipe'] });
  let output = ''; // on Ubuntu 24.04 with what the run writes to stderr: its xvfb-run joins the two
  let errors = '';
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
      file,
      output: () => withoutTheBus(output),
      errors: () => errors,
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
      assert.doesNotMatch(run.errors(), /^own-session: /m);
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

const CALLER_GONE = 'own-session: stopped: the process that started this run is gone; use nohup or setsid to detach';

test('a run whose caller is gone before it starts says so, and starts nothing', () => {
  const asked = spawnSync('bash', ['-c', 'true & CALLER=$!; wait; python3 "$1" $$ $CALLER - echo ran; exit', 'ask', path.join(path.dirname(OWN_SESSION), 'own_session.py')], { encoding: 'utf8' });
  assert.deepEqual([asked.status, asked.stdout, asked.stderr], [143, '', `${CALLER_GONE}\n`]);
});

test('what a leftover starts when it is told to end is on the list too', () => {
  const folder = mkdtempSync(path.join(os.tmpdir(), 'saffron-own-'));
  const file = (name) => path.join(folder, name);
  try {
    assert.equal(spawnSync('mkfifo', [file('up')]).status, 0);
    assert.equal(spawnSync('mkfifo', [file('never')]).status, 0);
    executable(file('late'), `echo up > "${file('up')}"\nread -r _ <> "${file('never')}"`);
    // It ends only once what it started is up, so that is there to be found.
    executable(file('leftover'), `trap 'setsid "${file('late')}" & read -r _ < "${file('up')}"; exit' TERM\necho up > "${file('up')}"\nread -r _ <> "${file('never')}"`);
    const asked = spawnSync('bash', ['-c', `. "$1"; in_own_session --left "$2" bash -c 'setsid "$1" & read -r _ < "$2"' run "$3" "$4"`, 'ask', OWN_SESSION, file('left'), file('leftover'), file('up')],
      { encoding: 'utf8', timeout: HANG_MS });
    assert.equal(asked.status, 0, asked.stderr);
    assert.equal(leftCount(file('left'), 'command', '/leftover$'), '1');
    assert.equal(leftCount(file('left'), 'command', '/late$'), '1');
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

// What own-session.sh's left_count says, as the check scripts ask it.
function leftCount(...args) {
  const asked = spawnSync('bash', ['-c', '. "$1"; shift; left_count "$@"', 'ask', OWN_SESSION, ...args], { encoding: 'utf8' });
  return asked.stdout.trim();
}

test('run-headless.sh: says what the run had left behind, also in a session of its own, before it stops it', async () => {
  await withRun(RUN_HEADLESS, async (run) => {
    await run.answer(0);
    await run.end();
    assert.deepEqual(run.left(), []);
    const list = run.file('out', 'left');
    // Not only the keeper's own children: the sleep's parent, the shell that leaked it, is there too.
    assert.equal(leftCount(list, 'command', '^sleep 86398$'), '1');
    assert.equal(leftCount(list, 'command', '^bash -c .*sleep 86398'), '1');
    assert.equal(leftCount(list, 'cwd', '-F', run.file('leaked in')), '2');
    assert.equal(leftCount(list, 'command', '^sleep 86397$'), '0');
    // A command line can hold a path or a value.
    assert.equal(statSync(list).mode & 0o777, 0o600);
  });
});

test('a list that is missing, cut short or no list is unknown, never none', () => {
  const folder = mkdtempSync(path.join(os.tmpdir(), 'saffron-own-'));
  try {
    const list = path.join(folder, 'left');
    assert.equal(leftCount(list, 'command', 'x'), 'unknown');
    for (const text of ['', 'left when the command ended\n', '1\t1\t/\tx\nend\n', 'left when the command ended\n1\t1\t/\tx\n']) {
      writeFileSync(list, text);
      assert.equal(leftCount(list, 'command', 'x'), 'unknown', JSON.stringify(text));
    }
    writeFileSync(list, 'left when the command ended\nend\n');
    assert.equal(leftCount(list, 'command', 'x'), '0');
    assert.equal(leftCount(list, 'command', 'end'), '0');
    assert.equal(leftCount(list, 'nothing', 'x'), 'unknown');
    assert.equal(leftCount(list, 'command', '['), 'unknown', 'a pattern that grep refuses');
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test('run-headless.sh: a run that was stopped leaves no list to judge', async () => {
  await withRun(RUN_HEADLESS, async (run) => {
    run.stop('SIGTERM');
    await run.end();
    assert.equal(existsSync(run.file('out', 'left')), false);
  });
});

test('run-headless.sh: it stops when the script that called it is gone', async () => {
  await withRun(RUN_HEADLESS, async (run) => {
    run.stop('SIGKILL');
    assert.deepEqual(await run.end(), { code: null, signal: 'SIGKILL' });
    assert.deepEqual(run.left(), []);
    assert.ok(run.errors().split('\n').includes(CALLER_GONE), run.errors());
  }, '"$@"; echo went on');
});

test('run-headless.sh: it stops too when a script started with nohup is gone, which only passed that on', async () => {
  await withRun(RUN_HEADLESS, async (run) => {
    run.stop('SIGKILL');
    await run.end();
    assert.deepEqual(run.left(), []);
  }, `trap '' HUP; exec bash -c '"$@"; echo went on' caller "$@"`);
});

for (const how of ['nohup', 'setsid']) {
  test(`run-headless.sh: detached with ${how}, it goes on without its caller`, async () => {
    await withRun(RUN_HEADLESS, async (run) => {
      run.stop('SIGKILL');
      await run.answer(0);
      await run.end();
      assert.deepEqual(run.left(), []);
      // It is written only by a run that came to its end.
      assert.equal(leftCount(run.file('out', 'left'), 'command', '^sleep 86398$'), '1');
    }, `${how} "$@" & wait; echo went on`);
  });
}

test('private-display.sh: a build in it starts no build server that other builds could share', async () => {
  await withRun(PRIVATE_DISPLAY, async (run) => {
    assert.equal(readFileSync(run.file('build'), 'utf8'), '1 false');
    await run.answer(0);
    await run.end();
  });
});
