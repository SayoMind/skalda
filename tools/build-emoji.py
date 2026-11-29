# Builds Skalda's emoji data from the official Unicode files.
# Usage: python -I tools/build-emoji.py <folder with emoji-test.txt, ann-<lang>.json, der-<lang>.json>
#   emoji-test.txt  https://unicode.org/Public/emoji/latest/emoji-test.txt
#   ann-<lang>.json https://raw.githubusercontent.com/unicode-org/cldr-json/main/cldr-json/cldr-annotations-full/annotations/<lang>/annotations.json
#   der-<lang>.json https://raw.githubusercontent.com/unicode-org/cldr-json/main/cldr-json/cldr-annotations-derived-full/annotationsDerived/<lang>/annotations.json
# Writes src/Skalda.Core/Content/Emoji/emoji.json.gz and emoji-kw.<lang>.json.gz (embedded resources).
# Only emoji up to MAX_VERSION are kept: newer ones are not in the Windows 11 emoji font and would show as boxes.
import gzip, json, os, re, sys

MAX_VERSION = 15.1
LANGS = ['en', 'ru', 'zh', 'es', 'de', 'fr', 'ja', 'ko', 'pt', 'ar', 'tr', 'it']
GROUPS = {  # emoji-test group -> Skalda category id
    'Smileys & Emotion': 'smileys', 'People & Body': 'people', 'Animals & Nature': 'animals', 'Food & Drink': 'food',
    'Activities': 'activities', 'Travel & Places': 'travel', 'Objects': 'objects', 'Symbols': 'symbols', 'Flags': 'flags',
}
ORDER = ['smileys', 'people', 'animals', 'food', 'activities', 'travel', 'objects', 'symbols', 'flags']
TONES = ['\U0001F3FB', '\U0001F3FC', '\U0001F3FD', '\U0001F3FE', '\U0001F3FF']

src = sys.argv[1]
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'Skalda.Core', 'Content', 'Emoji')
os.makedirs(out, exist_ok=True)

items = []          # [char, category index, tones or None]
index = {}          # base char -> item
group = None
line_re = re.compile(r'^([0-9A-F ]+?)\s*;\s*fully-qualified\s*#\s*(\S+)\s+E(\d+\.\d+)\s+(.*)$')
for line in open(os.path.join(src, 'emoji-test.txt'), encoding='utf-8'):
    line = line.rstrip('\n')
    if line.startswith('# group:'):
        group = GROUPS.get(line.split(':', 1)[1].strip())
        continue
    m = line_re.match(line)
    if not m or group is None:
        continue
    if float(m.group(3)) > MAX_VERSION:
        continue
    char = ''.join(chr(int(c, 16)) for c in m.group(1).split())
    tones = [t for t in TONES if t in char]
    if tones:
        if len(set(tones)) != 1:
            continue  # mixed tones in a group of people: the base and uniform tones are enough
        base = char
        for t in TONES:
            base = base.replace(t, '')
        # the base of a toned emoji may carry FE0F that the toned form drops
        item = index.get(base) or index.get(base + '️') or index.get(base.replace('️', ''))
        if item is None:
            continue
        if item[2] is None:
            item[2] = [''] * 5
        item[2][TONES.index(tones[0])] = char
        continue
    item = [char, ORDER.index(group), None]
    items.append(item)
    index[char] = item

for it in items:
    if it[2] is not None and '' in it[2]:
        it[2] = None  # incomplete tone set: offer only the default

data = {'v': 1, 'categories': ORDER, 'items': items}
with gzip.open(os.path.join(out, 'emoji.json.gz'), 'wt', encoding='utf-8') as f:
    json.dump(data, f, ensure_ascii=False, separators=(',', ':'))

def load(path):
    j = json.load(open(path, encoding='utf-8'))
    root = j.get('annotations') or j.get('annotationsDerived')
    return root['annotations']

for lang in LANGS:
    ann = {}
    for name in (f'der-{lang}.json', f'ann-{lang}.json'):  # plain annotations win over derived ones
        p = os.path.join(src, name)
        if os.path.exists(p):
            ann.update(load(p))
    kw = {}
    for char, _, _ in items:
        a = ann.get(char) or ann.get(char.replace('️', ''))
        if not a:
            continue
        name = (a.get('tts') or [''])[0]
        words = [w for w in a.get('default', []) if w and w != name]
        kw[char] = '|'.join([name] + words)
    with gzip.open(os.path.join(out, f'emoji-kw.{lang}.json.gz'), 'wt', encoding='utf-8') as f:
        json.dump(kw, f, ensure_ascii=False, separators=(',', ':'))
    print(lang, len(kw), 'of', len(items))
print(len(items), 'emoji,', sum(1 for i in items if i[2]), 'with skin tones')
