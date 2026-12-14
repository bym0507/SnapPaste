const fs = require("fs"),
  vm = require("vm"),
  assert = require("assert"),
  crypto = require("crypto");
const fixtures = require("child_process")
  .execFileSync("work/fixture.exe", { encoding: "ascii" })
  .trim()
  .split(/\s+/);
const script = fs
  .readFileSync("receive.html", "utf8")
  .split("<script>")[1]
  .split("</script>")[0]
  .replace("/*BOX*/", () => fs.readFileSync("work/box.min.js", "utf8"))
  .replace("/*TTL*/ 0", "60000")
  .replace("prepare();", "prepare();");
(async () => {
  for (const mode of [
    "text",
    "image",
    "local",
    "imageLocal",
    "imageDenied",
    "blocked",
    "tamper",
  ]) {
    const image = mode.startsWith("image"),
      [k, p, a] = fixtures.slice(image ? 3 : 0),
      nodes = {},
      cipher = Buffer.from(p, "base64");
    if (mode === "tamper") cipher[1] ^= 1;
    let calls = 0,
      got = null,
      field = null;
    const ctx = {
      URL,
      Uint8Array,
      Uint32Array,
      DataView,
      ArrayBuffer,
      TextDecoder,
      TextEncoder,
      Blob,
      btoa,
      atob,
      clearTimeout,
      setTimeout,
      addEventListener() {},
      location: { pathname: "/test", hash: "#" + k },
      history: { replaceState() {} },
      window: { close() {}, ClipboardItem: true },
      ClipboardItem: class {
        constructor(obj) {
          this.obj = obj;
        }
      },
      navigator:
        mode === "local" || mode === "imageLocal"
          ? {}
          : {
              clipboard: {
                writeText(t) {
                  if (mode === "blocked") throw Error();
                  got = t;
                },
                async write([v]) {
                  if (mode === "imageDenied") throw Error();
                  got = Buffer.from(await v.obj["image/png"].arrayBuffer())
                    .subarray(1, 4)
                    .toString();
                },
              },
            },
      document: {
        body: {
          classList: { add() {} },
          appendChild(e) {
            field = e;
          },
        },
        createElement() {
          return {
            select() {},
            setSelectionRange() {},
            focus() {},
            remove() {},
          };
        },
        execCommand(action) {
          assert.equal(action, "copy");
          got = field.value;
          return true;
        },
        getElementById(id) {
          return (nodes[id] ??= {
            hidden: true,
            async decode() {},
            removeAttribute() {},
            setAttribute() {},
          });
        },
      },
      fetch: async (path, { body }) => {
        calls++;
        const proof = crypto
          .createHmac("sha256", Buffer.from(k, "base64").subarray(32))
          .update(Buffer.from([2]))
          .digest("base64");
        assert.equal(
          Buffer.from(body).toString("base64"),
          calls === 1 ? proof : a,
        );
        return { ok: true, arrayBuffer: async () => cipher };
      },
    };
    await vm.runInNewContext(script, ctx);
    assert.equal(got, null);
    if (mode !== "tamper" && mode !== "imageLocal") {
      assert.equal(nodes.accept.hidden, false);
      await nodes.accept.onclick();
    } else assert(nodes.accept.hidden);
    if (mode === "imageLocal" || mode === "imageDenied") {
      assert.equal(calls, 2);
      assert.equal(got, null);
      assert(
        nodes.accept.hidden && !nodes.save.hidden && !nodes.preview.hidden,
      );
      assert.equal(nodes.title.textContent, "图片已接收");
    } else if (mode === "blocked" || mode === "tamper") {
      assert.equal(calls, 1);
      assert.equal(got, null);
    } else {
      assert.equal(calls, 2);
      assert.equal(got, image ? "PNG" : "手机接收 📎\nhttps://example.org");
    }
    vm.runInContext("clear()", ctx);
    console.log(mode, "passed");
  }
})();
