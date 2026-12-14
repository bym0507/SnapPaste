import cv2, subprocess, base64, io, http.client, urllib.parse
from PIL import Image
from cryptography.hazmat.primitives import hashes, hmac, padding
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
p = subprocess.Popen(['work/test.exe'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
for text, remote in [(False, False), (False, True), (True, False), (True, True)]:
    url, link = p.stdout.readline().split()
    u = urllib.parse.urlsplit(url)

    def call(path, data=None):
        c = http.client.HTTPConnection(u.hostname, u.port, timeout=4)
        c.request('POST' if data else 'GET', path, data)
        r = c.getresponse()
        return (r.status, r.read())
    assert call('/bad')[0] == 404
    assert b'capture="environment"' in call(u.path)[1]
    im = cv2.imread(f'work/q{remote}.png')
    count = sum((cv2.QRCodeDetector().detectAndDecode(cv2.resize(im, None, fx=k, fy=k))[0] == link for k in (0.75, 1, 1.5, 2)))
    print('QR', remote, count, '/4')
    assert count > 0 or cv2.QRCodeDetector().detectAndDecode(cv2.copyMakeBorder(im, 30, 30, 30, 30, cv2.BORDER_CONSTANT, value=(255, 255, 255)))[0] == link
    f = io.BytesIO()
    Image.new('RGB', (321, 430), 'red').save(f, 'JPEG')
    b = b'\x01' + '手写 π🥰\nhttps://example.com'.encode() if text else f.getvalue()
    try:
        assert call(u.path, b)[0] != 200
    except ConnectionError:
        pass
    k = base64.b64decode(link.split('#')[1])
    iv = bytes(range(16))
    pad = padding.PKCS7(128).padder()
    enc = Cipher(algorithms.AES(k[:32]), modes.CBC(iv)).encryptor()
    b = iv + enc.update(pad.update(b) + pad.finalize()) + enc.finalize()
    h = hmac.HMAC(k[32:], hashes.SHA256())
    h.update(b)
    b += h.finalize()
    try:
        assert call(u.path, b[:-1] + bytes([b[-1] ^ 1]))[0] != 200
    except ConnectionError:
        pass
    h = hmac.HMAC(k[32:], hashes.SHA256())
    h.update(bytes([1]) + b[-32:])
    assert call(u.path, b) == (200, base64.b64encode(h.finalize()))
    assert call(u.path)[0] == 404
    try:
        assert call(u.path, b)[0] == 404
    except (ConnectionResetError, ConnectionAbortedError):
        pass
    print('upload + replay passed', remote)
    p.stdin.write('n\n')
    p.stdin.flush()
assert p.wait() == 0
