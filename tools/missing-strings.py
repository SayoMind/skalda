# Lists localization keys used in the source (L.T("…"), _loc["…"], h:Loc.*="…") that en-US.json does not have.
# Usage: python tools/missing-strings.py
import glob, json, os, re

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src')
en = json.load(open(os.path.join(root, 'Skalda.Core', 'Localization', 'Strings', 'en-US.json'), encoding='utf-8-sig'))
keys = set()
for f in glob.glob(os.path.join(root, '**', '*.cs'), recursive=True) + glob.glob(os.path.join(root, '**', '*.xaml'), recursive=True):
    parts = os.path.normpath(f).split(os.sep)
    if 'bin' in parts or 'obj' in parts or not os.path.isfile(f):
        continue
    s = open(f, encoding='utf-8-sig').read()
    for m in re.finditer(r'(?:L\.T\(|_loc\[|L\.Service\[)"([a-zA-Z][\w.]+)"', s):
        keys.add(m.group(1))
    for m in re.finditer(r'h:Loc\.\w+="([a-zA-Z][\w.]+)"', s):
        keys.add(m.group(1))
missing = sorted(k for k in keys if k not in en and not k.endswith('.'))
print('\n'.join(missing))
print(len(missing), 'missing')
