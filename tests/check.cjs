const fs = require("fs"),
  vm = require("vm"),
  assert = require("assert"),
  c = require("crypto");
const box = fs.readFileSync("work/box.min.js", "utf8"),
  page = fs
    .readFileSync("mobile.html", "utf8")
    .split("<script>")[1]
    .split("</script>")[0];
(async () => {
  for (const online of [false, true])
    for (const ok of [true, false]) {
      const nodes = {},
        key = c.randomBytes(64),
        sample = "测试 🥰 π\nhttps://example.org";
      let closed = 0,
        count = 0;
      const ctx = {
        Uint8Array,
        Uint32Array,
        ArrayBuffer,
        DataView,
        TextEncoder,
        Blob,
        atob,
        btoa,
        AbortController,
        setTimeout,
        clearTimeout,
        crypto: online
          ? c.webcrypto
          : { getRandomValues: (a) => c.randomFillSync(a) },
        location: {
          protocol: online ? "https:" : "http:",
          hash: "#" + key.toString("base64"),
          pathname: "/sample",
        },
        history: { replaceState() {} },
        window: {
          close() {
            closed++;
          },
        },
        document: {
          getElementById(k) {
            return (nodes[k] ??= { dataset: {}, setAttribute() {} });
          },
        },
        fetch: async (path, opt) => {
          assert.equal(path, "/sample");
          const b = Buffer.from(await opt.body.arrayBuffer()),
            sign = (x) =>
              c.createHmac("sha256", key.subarray(32)).update(x).digest();
          assert(sign(b.subarray(0, -32)).equals(b.subarray(-32)));
          const dec = c.createDecipheriv(
            "aes-256-cbc",
            key.subarray(0, 32),
            b.subarray(0, 16),
          );
          assert.equal(
            Buffer.concat([
              dec.update(b.subarray(16, -32)),
              dec.final(),
            ]).toString(),
            String.fromCharCode(1) + sample,
          );
          count++;
          return {
            ok: true,
            text: async () =>
              ok
                ? sign(
                    Buffer.concat([Buffer.from([1]), b.subarray(-32)]),
                  ).toString("base64")
                : "OK",
          };
        },
      };
      vm.runInNewContext(
        page.replace("/*BOX*/", () => (online ? "" : box)),
        ctx,
      );
      await nodes.clip.onpaste({
        preventDefault() {},
        clipboardData: {
          getData() {
            return sample;
          },
        },
      });
      assert.equal(count, 1);
      assert.equal(closed, +ok);
      console.log("HTTPS", online, "valid ACK", ok, "passed");
    }
  const seal = new Function(box + ";return Box.seal")(),
    key = c.randomBytes(64),
    iv = c.randomBytes(16);
  for (const n of [1, 2, 4]) {
    const a = c.randomBytes(n * 1024 * 1024),
      ms = [];
    for (let i = 0; i < 7; i++) {
      let start = performance.now();
      seal(key, iv, a);
      ms.push(performance.now() - start);
    }
    console.log(n, "MiB median ms", ms.sort((a, b) => a - b)[3]);
  }
})();
