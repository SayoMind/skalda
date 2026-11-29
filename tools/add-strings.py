# Adds UI strings to every dictionary.
# Usage: python tools/add-strings.py tools/strings/<spec>.json
# A spec is a JSON list. Each entry is either
#   [key, english, russian]                      English and Russian are written; other languages get the English text
#                                                only when they do not have the key yet (their translations are kept), or
#   [key, {"en-US": "...", "ru-RU": "...", ...}] every language given is written (a full translation), or
#   [key, [en, ru, zh, es, de, fr, ja, ko, pt, ar, tr, it]] all 12 languages in this order, or
#   [key, [zh, es, de, fr, ja, ko, pt, ar, tr, it]]          the 10 languages besides English and Russian (translating an existing key).
# A spec can also be an object {"<lang tag>": {key: text, ...}, ...} to translate existing keys of one or more languages.
import json, collections, sys, os

ORDER = ['en-US', 'ru-RU', 'zh-CN', 'es-ES', 'de-DE', 'fr-FR', 'ja-JP', 'ko-KR', 'pt-BR', 'ar-SA', 'tr-TR', 'it-IT']
TEN = ORDER[2:]

spec = json.load(open(sys.argv[1], encoding='utf-8'))
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'Skalda.Core', 'Localization', 'Strings')
count = 0
for name in sorted(os.listdir(root)):
    if not name.endswith('.json'):
        continue
    tag = name[:-5]
    path = os.path.join(root, name)
    data = json.loads(open(path, encoding='utf-8-sig').read(), object_pairs_hook=collections.OrderedDict)
    en = json.loads(open(os.path.join(root, 'en-US.json'), encoding='utf-8-sig').read())
    if isinstance(spec, dict):
        for key, text in spec.get(tag, {}).items():
            if key not in en:
                raise SystemExit(f'{tag}: unknown key {key}')
            data[key] = text
            count += 1
    else:
        for entry in spec:
            key = entry[0]
            if isinstance(entry[1], list) and len(entry[1]) == len(TEN):
                if key not in en:
                    raise SystemExit(f'unknown key {key}')
                if tag in TEN:
                    data[key] = entry[1][TEN.index(tag)]
            elif isinstance(entry[1], list):
                if len(entry[1]) != len(ORDER):
                    raise SystemExit(f'{key}: expected {len(ORDER)} or {len(TEN)} texts')
                data[key] = entry[1][ORDER.index(tag)]
            elif isinstance(entry[1], dict):
                texts = entry[1]
                if tag in texts:
                    data[key] = texts[tag]
                elif key not in data:
                    data[key] = texts['en-US']
            else:
                _, en_text, ru = entry
                if tag == 'ru-RU':
                    data[key] = ru
                elif tag == 'en-US' or key not in data:
                    data[key] = en_text
    open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(data, ensure_ascii=False, indent=2) + '\n')
print(len(spec) if isinstance(spec, list) else count, 'entries')
