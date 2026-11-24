# Adds UI strings to every dictionary: English everywhere, Russian from the spec.
# Usage: python tools/add-strings.py tools/strings/<spec>.json
# A spec is a JSON list of [key, english, russian]. English and Russian texts are always written;
# other languages get the English text only when they do not have the key yet (their translations are kept).
import json, collections, sys, os

spec = json.load(open(sys.argv[1], encoding='utf-8'))
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'Kerno.Core', 'Localization', 'Strings')
for name in sorted(os.listdir(root)):
    if not name.endswith('.json'):
        continue
    tag = name[:-5]
    path = os.path.join(root, name)
    data = json.loads(open(path, encoding='utf-8-sig').read(), object_pairs_hook=collections.OrderedDict)
    for key, en, ru in spec:
        if tag == 'ru-RU':
            data[key] = ru
        elif tag == 'en-US' or key not in data:
            data[key] = en
    open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(data, ensure_ascii=False, indent=2) + '\n')
print(len(spec), 'keys')
