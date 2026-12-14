import { cbc } from "@noble/ciphers/aes";
import { hmac } from "@noble/hashes/hmac";
import { sha256 } from "@noble/hashes/sha256";
export function seal(key, iv, plain) {
  const cipher = cbc(key.subarray(0, 32), iv).encrypt(plain);
  const buf = new Uint8Array(16 + cipher.length + 32);
  buf.set(iv);
  buf.set(cipher, 16);
  const sign = (x) => hmac(sha256, key.subarray(32), x);
  const tag = sign(buf.subarray(0, -32));
  buf.set(tag, buf.length - 32);
  return {
    buf,
    ack: btoa(String.fromCharCode(...sign(Uint8Array.of(1, ...tag)))),
  };
}
