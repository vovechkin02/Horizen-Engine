#!/usr/bin/env python3
"""Regenerate the literal Lua binding-site inventory without loading Unity.

The inventory records source sites, not unique runtime API names. Runtime-generated
names, aliases, conditional registration and native task schemas require the VM.
"""
import argparse
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'Documentation' / 'LuaBindingIndex.json'
# The token pass excludes comments and verbatim C# strings (including embedded Lua).
# It preserves offsets and ordinary quoted names used by registration calls.
TOKEN = re.compile(r'//[^\n]*|/\*[\s\S]*?\*/|(?:\$@|@\$|@)"(?:""|[^"])*"|\$?"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'')
IDENT = r'[A-Za-z_][A-Za-z_0-9]*(?:\.[A-Za-z_][A-Za-z_0-9]*)*'
PATTERNS = [
    ('native', re.compile(r'\bBind\s*\(\s*(' + IDENT + r')\s*,\s*"([^"\\]+)"\s*,\s*(\d+)\s*,\s*(\d+)\s*,')),
    ('handle', re.compile(r'\b(Method|Both|method)\s*\(\s*(?:(' + IDENT + r')\s*,\s*)?"([^"\\]+)"\s*,\s*(\d+)\s*,\s*(?:(\d+)\s*,\s*)?')),
    ('log', re.compile(r'\bRegisterLog\s*\(\s*(' + IDENT + r')\s*,\s*"([^"\\]+)"\s*,')),
    ('lua-helper', re.compile(r'\bApiContracts\.Record\s*\(\s*(.*?)\s*,\s*"([^"\\]+)"\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(true|false)\s*\)')),
]


def scrub(match):
    token = match.group()
    if token.startswith(('//', '/*', '@"', '$@"', '@$"')):
        return ''.join('\n' if char == '\n' else ' ' for char in token)
    return token


def collect():
    sites = []
    for path in sorted((ROOT / 'Runtime').rglob('*.cs')):
        original = path.read_text(encoding='utf-8-sig')
        source = TOKEN.sub(scrub, original)
        for kind, pattern in PATTERNS:
            for match in pattern.finditer(source):
                if kind == 'handle':
                    helper, receiver, name, minimum, maximum = match.groups()
                    # The handle helper adds the receiver to the native callback's count.
                    minimum, maximum = int(minimum) + 1, int(maximum or minimum) + 1
                    receiver = receiver or helper
                    enforced = True
                elif kind == 'log':
                    receiver, name = match.groups()
                    minimum = maximum = 1
                    enforced = True
                elif kind == 'lua-helper':
                    receiver, name, minimum, maximum, flag = match.groups()
                    minimum, maximum = int(minimum), int(maximum)
                    enforced = flag == 'true'
                else:
                    receiver, name, minimum, maximum = match.groups()
                    minimum, maximum = int(minimum), int(maximum)
                    enforced = True
                if minimum > maximum:
                    raise ValueError(f'{path}: inverted arity for {name}')
                line = original.count('\n', 0, match.start()) + 1
                sites.append(dict(source=path.relative_to(ROOT).as_posix(), line=line,
                                  kind=kind, receiver=receiver, member=name,
                                  minArgs=minimum, maxArgs=maximum, arityEnforced=enforced))
    sites.sort(key=lambda site: (site['source'], site['line'], site['member']))
    return {'schema': 1, 'description': 'Literal registration sites; counts include explicit self for native handle methods. Not a list of unique runtime API paths or a type checker.', 'siteCount': len(sites), 'sites': sites}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true', help='Fail if the committed inventory is stale.')
    args = parser.parse_args()
    inventory = collect()
    serialized = json.dumps(inventory, ensure_ascii=False, indent=2) + '\n'
    if args.check:
        if not OUT.is_file() or OUT.read_text(encoding='utf-8') != serialized:
            raise SystemExit('Lua binding index is stale; regenerate it.')
    else:
        OUT.write_text(serialized, encoding='utf-8')
    print(f"{inventory['siteCount']} literal registration sites")


if __name__ == '__main__':
    main()
