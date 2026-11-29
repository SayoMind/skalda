# Lists strings that a non-English dictionary still has in English (the same text as en-US).
# Usage: python tools/untranslated.py [lang]        prints counts, or the keys and texts of one language
#        python tools/untranslated.py --export DIR   writes DIR/<lang>.json with {key: english} to translate
# Short international terms (Skalda, OK, PIN, SQLite, URL…) and texts without letters are not counted;
# the same rule is applied by LocalizationCompletenessTests.
import json, os, re, sys

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'Skalda.Core', 'Localization', 'Strings')
ALLOWED = {
    'skalda', 'ok', 'sqlite', 'sid', 'pin', 'email', 'e-mail', 'url', 'windows', 'upn', 'fts5', 'html', 'markdown', 'notion',
    'csv', 'json', 'pdf', 'zip', 'mica', 'mica alt', 'acrylic', 'ldap', 'kerberos', 'ntlm', 'dpapi', 'ed25519', 'samba',
    'active directory', 'oklch', 'tex', 'id', 'api', 'ai', 'lan', 'utc', 'wal', 'gif', 'png', 'jpg', 'webp', 'telegram',
}

def letters(text):
    t = re.sub(r'\{[^}]*\}', ' ', text)
    return re.sub(r'[^A-Za-z]+', ' ', t).strip()

def untranslated(lang):
    en = json.load(open(os.path.join(root, 'en-US.json'), encoding='utf-8-sig'))
    d = json.load(open(os.path.join(root, lang + '.json'), encoding='utf-8-sig'))
    out = {}
    for k, v in en.items():
        if not isinstance(v, str) or d.get(k) != v:
            continue
        words = letters(v).lower()
        if not words:
            continue
        original = [w for w in re.split(r'\s+', letters(v)) if w]
        rest = [w.lower() for w in original if not w.isupper() and w.lower() not in ALLOWED]  # acronyms (KB, FAQ, WCAG) are international
        phrase_ok = words in ALLOWED
        if rest and not phrase_ok:
            out[k] = v
    return out

langs = [f[:-5] for f in sorted(os.listdir(root)) if f.endswith('.json') and f != 'en-US.json']
if len(sys.argv) > 2 and sys.argv[1] == '--export':
    os.makedirs(sys.argv[2], exist_ok=True)
    for l in langs:
        json.dump(untranslated(l), open(os.path.join(sys.argv[2], l + '.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
elif len(sys.argv) > 1:
    for k, v in untranslated(sys.argv[1]).items():
        sys.stdout.buffer.write((k + ' = ' + v + chr(10)).encode('utf-8'))
else:
    for l in langs:
        print(l, len(untranslated(l)))
