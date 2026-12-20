#!/usr/bin/env python3
"""Writes the skill's tables of the template repositories from their source.

    python3 scripts/sync-templates.py <IronNet.TestAPI folder> [<IronNet.Client folder>]

references/template-features.md: every request of the Web API template with its route, kind,
roles, permission, cache and audit attributes. references/client-pages.md: every screen of the
Client with its route, menu permission and the endpoints it calls. Run by /ironnet:sync-skill;
the repositories are not part of IronNet, so CI does not check these files.
"""
import re
import sys
from pathlib import Path

SKILL = Path(__file__).resolve().parent.parent / 'plugins' / 'ironnet' / 'skills' / 'ironnet' / 'references'
SKIP = {'bin', 'obj', 'node_modules', '.git', 'Migrations'}


def sources(root: Path, pattern: str):
    return [f for f in sorted(root.rglob(pattern)) if not SKIP & set(f.parts)]


def attr_args(text: str, name: str) -> list[str]:
    return [m.group(1) for m in re.finditer(rf'\[{name}\(([^\]]*)\)\]', text)]


def requests(api: Path) -> dict[str, dict]:
    found: dict[str, dict] = {}
    for f in sources(api, '*.cs'):
        if '/Features/' not in f.as_posix():
            continue
        text = f.read_text(encoding='utf-8')
        m = re.search(r'((?:\[[^\n]*\]\s*)*)public\s+(?:sealed\s+)?(?:class|record)\s+(\w+)[^\n{]*?:\s*([^\n{]*)', text)
        if not m or not re.search(r'\b(ICommand|IRequest)\b', m.group(3)):
            continue
        attrs, name, bases = m.group(1), m.group(2), m.group(3)
        cache = attr_args(attrs, 'Cacheable')
        found[name] = {
            'feature': f.as_posix().split('/Features/')[1].split('/')[0],
            'kind': 'command' if 'ICommand' in bases else 'query',
            'roles': ', '.join(re.findall(r'"([^"]+)"', ' '.join(attr_args(attrs, 'RequireRole')))),
            'permission': ', '.join(re.findall(r'"([^"]+)"', ' '.join(attr_args(attrs, 'RequirePermission')))),
            'anonymous': '[AllowAnonymousRequest' in attrs,
            'cache': (re.findall(r'"([^"]+)"', cache[0]) or [''])[0] + (' (per user)' if cache and 'PerUser = true' in cache[0] else '') if cache else '',
            'removes': ', '.join(re.findall(r'"([^"]+)"', ' '.join(attr_args(attrs, 'CacheRemove')))),
            'audit': '[AuditLog' in attrs,
        }
    return found


def routes(api: Path) -> dict[str, str]:
    """Request type -> 'VERB api/v1/Controller/route' from the controllers."""
    out: dict[str, str] = {}
    for f in sources(api, '*Controller.cs'):
        text = f.read_text(encoding='utf-8')
        controller = f.stem.removesuffix('Controller')
        for m in re.finditer(r'\[Http(Get|Post|Put|Patch|Delete)(?:\("([^"]*)"\))?\](.*?)(?=\[Http(?:Get|Post|Put|Patch|Delete)|\Z)', text, re.S):
            verb, route, body = m.group(1).upper(), m.group(2) or '', m.group(3)
            path = f'api/v1/{controller}' + (f'/{route}' if route else '')
            for t in re.findall(r'\bnew\s+(\w+(?:Command|Query))\b|\[FromBody\]\s+(\w+)', body):
                name = t[0] or t[1]
                out.setdefault(name, f'{verb} {path}')
    return out


def template_table(api: Path) -> str:
    reqs, paths = requests(api), routes(api)
    text = ('<!-- Generated from IronNet.TestAPI by scripts/sync-templates.py (/ironnet:sync-skill). -->\n'
            '# Template requests\n\n'
            'Every request of the Web API template: route, kind, who may call it, cache. Projects made from\n'
            'the template start with these; read the file before changing one. "anonymous" means\n'
            '`[AllowAnonymousRequest]`; an empty roles/permission cell on a non-anonymous request means any\n'
            'signed-in user.\n')
    for feature in sorted({r['feature'] for r in reqs.values()}):
        text += f'\n## {feature}\n\n| Request | Route | Kind | Roles | Permission | Cache | Clears |\n|---|---|---|---|---|---|---|\n'
        for name, r in sorted((n, r) for n, r in reqs.items() if r['feature'] == feature):
            who = 'anonymous' if r['anonymous'] else r['roles']
            kind = r['kind'] + (', audited' if r['audit'] else '')
            text += f"| `{name}` | {('`' + paths[name] + '`') if name in paths else '—'} | {kind} | {who} | {r['permission'] and '`' + r['permission'] + '`'} | {r['cache'] and '`' + r['cache'] + '`'} | {r['removes'] and '`' + r['removes'] + '`'} |\n"
    return text


def endpoints(client: Path) -> dict[str, str]:
    """RTK Query hook -> 'METHOD /url'."""
    out: dict[str, str] = {}
    for f in sources(client / 'src' / 'api' / 'endpoints', '*.ts'):
        for m in re.finditer(r'(\w+):\s*b\.(query|mutation)<[^\n]*?\{\s*query:\s*([^\n]*)', f.read_text(encoding='utf-8')):
            name, kind, q = m.groups()
            url = re.search(r"[`'](/[^`']*)[`']", q)
            method = re.search(r"method:\s*'(\w+)'", q)
            hook = 'use' + name[0].upper() + name[1:] + ('Query' if kind == 'query' else 'Mutation')
            out[hook] = f"{method.group(1) if method else 'GET'} {url.group(1) if url else '?'}".replace('${', '{')
    return out


def client_table(client: Path) -> str:
    src = client / 'src'
    app = (src / 'App.tsx').read_text(encoding='utf-8')
    nav = (src / 'app' / 'nav.ts').read_text(encoding='utf-8')
    components = dict(re.findall(r"const (\w+) = page\(\(\) => import\('\./pages/(\w+)'\)", app))
    pages = dict(re.findall(r"'(/[^']*)':\s*(\w+)", app.split('const PAGES', 1)[1]))
    groups = {k: v for k, v in re.findall(r'const (\w+) = (\[[^\]]*\])', nav)}
    hooks = endpoints(client)
    text = ('<!-- Generated from IronNet.Client by scripts/sync-templates.py (/ironnet:sync-skill). -->\n'
            '# Client screens\n\n'
            'Every menu screen of the IronNet Client: route, the roles and permission its menu entry needs\n'
            '(`src/app/nav.ts`, the same as the API\'s list query), its component and the endpoints it calls.\n'
            'Signed-out pages: `/login`, `/register`, `/forgot-password`.\n\n'
            '| Route | Menu label | Needs | Component | Calls |\n|---|---|---|---|---|\n')
    for line in nav.splitlines():
        m = re.search(r"\{ path: '([^']*)', label: '([^']*)'", line)
        if not m:
            continue
        path, label = m.group(1), m.group(2)
        need = (re.search(r'need: \{([^}]*)\}', line) or re.match('()', '')).group(1)
        roles = re.search(r'roles: (\w+)', need)
        perm = re.search(r"permission: '([^']+)'", need)
        needs = ', '.join(filter(None, [re.sub(r"[\[\]']", '', groups.get(roles.group(1), roles.group(1))) if roles else '',
                                        f'`{perm.group(1)}`' if perm else '']))
        component = pages.get(path, '')
        file = src / 'pages' / f'{components.get(component, component)}.tsx'
        calls = []
        if file.exists():
            body = file.read_text(encoding='utf-8')
            part = re.search(rf'export function {component}\b(.*?)(?=\nexport function |\Z)', body, re.S)
            used = set(re.findall(r'\b(use\w+(?:Query|Mutation))\b', part.group(1) if part else body))
            # Hooks used by components the page renders from the same file are counted too.
            calls = sorted({hooks[h] for h in used if h in hooks})
        text += f"| `{path}` | `{label}` | {needs or 'signed in'} | `{component}` ({file.name}) | {'<br>'.join(f'`{c}`' for c in calls) or '—'} |\n"
    return text


def main() -> None:
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    api = Path(sys.argv[1])
    (SKILL / 'template-features.md').write_text(template_table(api), encoding='utf-8')
    print('wrote', SKILL / 'template-features.md')
    if len(sys.argv) > 2:
        (SKILL / 'client-pages.md').write_text(client_table(Path(sys.argv[2])), encoding='utf-8')
        print('wrote', SKILL / 'client-pages.md')


if __name__ == '__main__':
    main()
