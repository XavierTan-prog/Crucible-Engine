"""Lossless load/save for Crucible .cprefab / .scene JSON: numbers keep their exact text, CRLF kept."""
import json, re
M = '\x00F:'
class Doc:
    def __init__(self, path):
        self.path = path; self.raw = open(path, encoding='utf-8', newline='').read()
        self.data = json.loads(self.raw, parse_float=lambda s: M + s)
        self.ok = self.text() == self.raw
    def text(self):
        nl = '\r\n' if '\r\n' in self.raw else '\n'
        out = json.dumps(self.data, indent=4, ensure_ascii=False)
        out = re.sub(r'"\\u0000F:([^"]+)"', r'\1', out)
        return out.replace('\n', nl) + self.raw[len(self.raw.rstrip('\r\n')):]
    def save(self, path=None):
        assert self.ok, 'file does not round-trip: ' + self.path
        open(path or self.path, 'w', encoding='utf-8', newline='').write(self.text())
def F(x):
    """A float to store: 1.0 -> 1.0, 0.55 -> 0.55"""
    return M + repr(float(x))
def num(v):
    return float(v[len(M):]) if isinstance(v, str) and v.startswith(M) else v
