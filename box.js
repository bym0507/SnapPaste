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
export function proof(key) {
  return hmac(sha256, key.subarray(32), Uint8Array.of(2));
}
export function open(key, packet) {
  if (packet.length < 64 || packet.length % 16) throw Error();
  const sign = (x) => hmac(sha256, key.subarray(32), x);
  const tag = sign(packet.subarray(0, -32));
  let diff = 0;
  for (let i = 0; i < 32; i++) diff |= tag[i] ^ packet[packet.length - 32 + i];
  if (diff) throw Error();
  const plain = cbc(key.subarray(0, 32), packet.subarray(0, 16)).decrypt(
    packet.subarray(16, -32),
  );
  return { plain, receipt: sign(Uint8Array.of(3, ...tag)) };
}
