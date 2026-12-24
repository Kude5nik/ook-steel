"""Finds user texts that a language file does not cover: python3 tools/check_lang.py ru [word]
Every string literal of the plugin is translated the way Lang.T does it; what keeps English words is listed with its file and line.
Also lists lines of the file whose English text is in no source file any more, and lines that stand twice."""
import re, sys, glob, os
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEV = ('SelfTest', 'ComboTest', 'RecommendTest', 'TypesTest', 'MassTest', 'PairTest', 'CapTest', 'CutterTest', 'UiShots', 'EachTest', 'Probe', 'CasePicture', 'ColorsShots', 'CommandFile', 'RoofTest', 'ColorsTest', 'FamilyEnglish', 'BlindBolt.cs', 'ParamNames', 'CutterFamily')
OK = set('mm d p e a b c h w t g x y z min max kf tw tf hb n k M L id ids Revit Ook EN DSTU DIN SCI AISC ISO DBN pyRevit GitHub YouTube h1 st no Pavel Semko Steel Connections Eurocode bolt'.split())

def load(code):
    m, twice = {}, []
    for raw in open(f'{ROOT}/src/Ook.Steel.Core/Lang/{code}.txt', encoding='utf-8-sig'):
        line = raw.rstrip('\r\n')
        if line.lstrip().startswith('#') or not line.strip(): continue
        i = line.find(' => ')
        if i <= 0: print('BAD LINE', line); continue
        en, tr = line[:i].strip().replace('\\n', '\n'), line[i + 4:].strip().replace('\\n', '\n')
        if en in m: twice.append(en)
        m[en] = tr
    return m, twice

def strings(src):
    """(position, text, interpolated, before) of every string literal; {…} parts become \\0."""
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        if src.startswith('//', i): i = src.find('\n', i); i = n if i < 0 else i; continue
        if src.startswith('/*', i): i = src.find('*/', i) + 2; continue
        if c == "'":
            i += 4 if src[i + 1] == '\\' else 3; continue
        m = re.match(r'(\$@|@\$|\$|@)?"', src[i:i + 3])
        if not m: i += 1; continue
        pre = m.group(1) or ''; start = i; i += m.end(); out = ''; verb = '@' in pre; interp = '$' in pre
        while i < n:
            c = src[i]
            if verb and src.startswith('""', i): out += '"'; i += 2; continue
            if c == '"': i += 1; break
            if c == '\\' and not verb: out += {'n': '\n', 't': '\t'}.get(src[i + 1], src[i + 1]); i += 2; continue
            if interp and c == '{':
                if src[i + 1] == '{': out += '{'; i += 2; continue
                depth, j = 1, i + 1
                while depth:
                    if src[j] == '"':
                        j += 1
                        while src[j] != '"': j += 2 if src[j] == '\\' else 1
                    depth += {'{': 1, '}': -1}.get(src[j], 0); j += 1
                yield from ((start, t, False, 'x') for _, t, _, _ in strings(src[i + 1:j - 1]))
                out += '\0'; i = j; continue
            if interp and src.startswith('}}', i): out += '}'; i += 2; continue
            out += c; i += 1
        yield start, out, interp, src[max(0, start - 60):start]

def main():
    code = sys.argv[1]; m, twice = load(code)
    rx = re.compile(r'(?<![^\W_])(' + '|'.join(re.escape(k) for k in sorted((k for k in m if len(k) > 1), key=len, reverse=True)) + r')(?![^\W_])')
    alltext, seen = '', set()
    for f in sorted(glob.glob(f'{ROOT}/src/**/*.cs', recursive=True)):
        if '/obj/' in f or '/bin/' in f: continue
        src = open(f, encoding='utf-8-sig').read().replace('\r\n', '\n'); dev = any(d in os.path.basename(f) for d in DEV)
        for pos, s, interp, before in strings(src):
            alltext += s + '\n'
            if dev or s in seen or re.search(r'(Log\.Write|Log\.Error|Say|Note|StartsWith|EndsWith|Contains|IndexOf|Hex|Uri|new Transaction|TransactionGroup)\(\w*,? ?$', before) or re.search(r'(case|==|!=) $', before): continue
            if s.startswith('BeamColumn.') or '://' in s or ' ' not in s.strip() and not re.match(r'^[A-Z][a-z]+( ?…|:)?$', s.strip()): continue
            seen.add(s)
            left = '' if s in m else rx.sub('\1', s)
            words = [w for w in re.findall(r"[A-Za-z][A-Za-z'’-]+", left) if w not in OK and not re.match(r'^[A-Z]\w?\d*$|^[A-Z]+$', w)]
            if words: print(f'{os.path.relpath(f, ROOT)}:{src.count(chr(10), 0, pos) + 1}: {s.replace(chr(10), "|").replace(chr(0), "{}")}   <<{" ".join(words)}>>')
    for k in twice: print('TWICE', k)
    if 'old' in sys.argv:
        flat = alltext
        for k in m:
            if k not in flat: print('OLD', k)
main()
