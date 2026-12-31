# Run in a fresh test directory. These archives contain only generated data.
import zipfile, pathlib, json, os, tarfile, io
d = pathlib.Path('fixtures')
d.mkdir(exist_ok=True)
os.chdir(d)
tests = []

def add(name, expected, mode='Auto', data=''):
    tests.append('|'.join([name, expected, mode, data]))

def create(name, entries):
    with zipfile.ZipFile(name, 'w', compression=zipfile.ZIP_DEFLATED) as z:
        for k, v in entries:
            z.writestr(k, v)

def legacy(name, encoding, actual, ref=True, mode='Auto'):
    n = actual.encode(encoding)
    fallback = b'k' * (len(n) - 4) + b'.png'
    create(name, [('level.adofai', json.dumps({'settings': {'bgImage': actual[:-3] + 'PNG' if ref else 'other.png'}}, ensure_ascii=False)), (fallback.decode(), 'test')])
    f = pathlib.Path(name)
    f.write_bytes(f.read_bytes().replace(fallback, n))
    add(name, actual, mode, 'test')
for enc, t in [('gbk', '背景'), ('big5', '圖片'), ('cp932', 'ぼかし'), ('cp949', '배경'), ('utf8', '背景')]:
    legacy(enc + '.zip', enc, t + '.png')
legacy('no-reference.zip', 'gbk', '背景.png', False)
legacy('force.zip', 'big5', '臺灣.png', False, 'Big5')
legacy('force2.zip', 'utf8', '圖片.png', False, 'UTF8')
create('root.zip', [('./', ''), ('./level.adofai', '{}'), ('./sub/图.png', 'img')])
add('root.zip', 'sub/图.png', data='img')
create('level.adozip', [('level.adofai', '{}'), ('sub/图.png', 'img')])
add('level.adozip', 'level.adofai', data='{}')
add('level.adozip', 'EXISTS')
create('empty.zip', [('zero.png', '')])
add('empty.zip', 'zero.png')
create('conflict.zip', [('image', 'a'), ('image/b.png', 'b')])
add('conflict.zip', 'FAIL')
create('duplicate.zip', [('image.png', 'a'), ('IMAGE.png', 'b')])
add('duplicate.zip', 'FAIL')
create('invalid.zip', [('broken?.png', 'a')])
add('invalid.zip', 'FAIL')
create('bad.zip', [('level.adofai', '{}'), ('music.ogg', b'abcd' * 5000)])
p = pathlib.Path('bad.zip')
x = bytearray(p.read_bytes())
x[x.find(b'music.ogg') + 14] ^= 80
p.write_bytes(x)
add('bad.zip', 'FAIL')
with tarfile.open('inner.tar.gz', 'w:gz') as tf:
    t = tarfile.TarInfo('level.adofai')
    t.size = 2
    tf.addfile(t, io.BytesIO(b'{}'))
add('inner.tar.gz', 'level.adofai', data='{}')
if not pathlib.Path('large.zip').exists():
    create('large.zip', [('video.mp4', b'0' * (64 * 1024 * 1024))])
add('large.zip', 'video.mp4')
create('many.zip', [(f'folder/entry{i}.png', 'test') for i in range(512)])
add('many.zip', 'folder/entry511.png', data='test')
add('solid.7z', 'entry49.txt')
pathlib.Path('list.txt').write_text('\n'.join(tests), encoding='utf8')

# Integration samples for third-party downloaders.
create('wrapped.zip', [
    ('pack/', ''), ('pack/level/', ''), ('pack/level/level.adofai', '{}'),
    ('pack/level/extra.adofai', '{"extra":true}'), ('pack/level/backup.adofai', '{}'),
    ('pack/level/.hidden.adofai', '{}'), ('pack/level/images/pic.png', 'pic'),
    ('__MACOSX/extra.adofai', '{}')])
create('long.zip', [('level.adofai', '{}'), ('a' * 216 + '.png', 'pic')])
create('deep.zip', [('dir/' * 33 + 'level.adofai', '{}')])
create('dup-level.zip', [('level.adofai', '{}'), ('LEVEL.adofai', '{"duplicate":true}')])
pathlib.Path('notzip.zip').write_bytes(b'7z\xbc\xaf\x27\x1c')
pathlib.Path('plain.adofai').write_text('{}')
