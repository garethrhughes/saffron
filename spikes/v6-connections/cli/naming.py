"""The naming rule proposed for a connection's tool (V6 b): <connection>__<tool>, at most 107 characters."""
import hashlib, re
PREFIX = "mcp__saffron-bridge__"; MOST = 128 - len(PREFIX)          # 107
CONNECTION = re.compile(r"[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?\Z")  # 1 to 32, no underscore, so the first "__" always ends it
PLAIN = re.compile(r"[A-Za-z0-9_-]{1,73}\Z")                        # 107 - 32 - 2: the same limit for every connection
HASHED = re.compile(r".*-h[0-9a-f]{16}\Z", re.S)                    # a server's own name of this shape is hashed too
def name(connection, tool):
    if not CONNECTION.match(connection): raise ValueError(connection)
    if PLAIN.match(tool) and not HASHED.match(tool): return f"{connection}__{tool}"
    digest = hashlib.sha256(tool.encode("utf-8", "surrogatepass")).hexdigest()[:16]
    return f"{connection}__{re.sub(r'[^A-Za-z0-9_-]', '_', tool)[:55]}-h{digest}"
if __name__ == "__main__":
    import itertools, random
    rng = random.Random(6); alphabet = "ab_-.A/ \u00e9"; seen = {}; n = 0
    tools = {"".join(t) for k in range(0, 5) for t in itertools.product(alphabet, repeat=k)} | {"x" * k for k in range(60, 200)}
    tools |= {"".join(rng.choice(alphabet) for _ in range(rng.randint(50, 130))) for _ in range(20000)}
    tools |= {name("a", t)[3:] for t in list(tools)[:5000]}         # a server that copies the rule's own output
    for c in ("a", "a-b", "b", "run", "a" * 32):
        for t in tools:
            out = name(c, t); n += 1
            assert re.fullmatch(r"[a-zA-Z0-9_-]{1,128}", PREFIX + out), out
            assert seen.setdefault(out, (c, t)) == (c, t), (out, seen[out], (c, t))
            assert out not in ("approve", "run", "check_saffron_file")
    print(f"{n} names, no collision, longest {max(map(len, seen))} of {MOST}")
