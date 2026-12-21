#!/usr/bin/env python3
"""Regenerates the Claude skill's guide-derived references and plugin versions.

The skill's guide (SKILL.md, conventions, pitfalls, examples) is written by hand;
the API references are cut from GUIDE.md and the upgrade guide from CHANGELOG.md
so they cannot drift from them.

    python3 scripts/build-skill.py           write the files
    python3 scripts/build-skill.py --check   fail if they are out of date
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILL = ROOT / 'plugins' / 'ironnet' / 'skills' / 'ironnet'

# GUIDE.md '## ' section -> reference file. A new section must be placed here,
# otherwise the build fails: a feature the skill does not know is silently missing.
TOPICS = {
    'setup.md': ('Packages, setup and configuration',
                 ['Packages', 'Quick start', 'Configuration', 'Secret vaults', 'Language keys']),
    'pipeline.md': ('Request pipeline, attributes, validation and analyzers',
                    ['The request pipeline', 'Distributed locks', 'Validation messages', 'Analyzers']),
    'data.md': ('Data: filtering, paging, events, sagas, encryption, history, tenants, search, workflows, comments/attachments/activity, import/export',
                ['Filtering, sorting and specifications', 'Domain events and the outbox', 'Sagas', 'Field encryption',
                 'Change history', 'Multi-tenancy', 'Full-text search', 'Workflows and approvals', 'Comments, attachments and activity',
                 'Import and export (CSV, Excel)', 'Personal data (KVKK / GDPR)']),
    'auth.md': ('Authentication: 2FA, sessions, external logins, passkeys, impersonation',
                ['Two-factor authentication', 'Sessions and devices', 'External logins and passkeys',
                 'Impersonation']),
    'messaging.md': ('Jobs, mail, notifications, SMS/push, webhooks, reports',
                     ['Background jobs', 'Mail templates', 'Notifications', 'SMS and push', 'Webhooks',
                      'Scheduled reports']),
    'web.md': ('HTTP and API surface: outgoing HTTP, ETags, versions, OpenAPI, settings, flags, telemetry',
               ['Outgoing HTTP', 'ETags and conditional requests', 'API versions', 'OpenAPI',
                'Runtime settings', 'Feature flags', 'Telemetry']),
    'files.md': ('Files: storage, upload checks, images, PDF documents',
                 ['Cloud storage', 'Upload checks', 'Images', 'PDF documents']),
    'turkiye.md': ('Turkey: TCKN/VKN/IBAN, NVİ check, money and TCMB rates, payments, subscriptions and quotas, e-invoices',
                   ['Turkish values', 'Money and exchange rates', 'Payments (iyzico, PayTR, Stripe)', 'Plans, subscriptions and quotas',
                    'Cargo (Yurtiçi, Aras, MNG, Sürat)', 'E-invoices (e-Fatura, e-Arşiv)']),
    'ai.md': ('AI: Claude, OpenAI, Ollama, the assistant and semantic search', ['AI (Claude, OpenAI, Ollama)']),
    'testing.md': ('Testing with IronNetTestHost', ['Testing']),
}
# Sections for people working on IronNet itself, not for its users.
SKIPPED = {'Development', 'License'}


def sections(readme: str) -> dict[str, str]:
    found: dict[str, str] = {}
    parts = re.split(r'^## ', readme, flags=re.M)
    for part in parts[1:]:
        title, _, body = part.partition('\n')
        found[title.strip()] = body.strip('\n')
    return found


KEY_LIST = re.compile(r'(?:New language keys?|Language keys?|Keys):\s*(.+?)(?:\.\s|\.$|$)')


def upgrade_guide(changelog: str) -> str:
    """Per version: the Upgrade notes, every inline '**Upgrade:**' and the language keys to add."""
    text = ('<!-- Generated from CHANGELOG.md by scripts/build-skill.py; edit the changelog, not this file. -->\n'
            '# Upgrading IronNet\n\n'
            'What a project must change when it moves to a newer IronNet. Read every version between the one\n'
            'the project uses (`IronNet*` package versions, or the DLLs it references) and the new one.\n'
            'New language keys go into **every** `lang/*.json` of the project.\n')
    for part in re.split(r'^## ', changelog, flags=re.M)[1:]:
        title, _, body = part.partition('\n')
        steps: list[str] = []
        keys: list[str] = []
        section = ''
        for line in body.splitlines():
            if line.startswith('### '):
                section = line[4:].strip()
                continue
            if not line.startswith('- '):
                continue
            item = line[2:].strip()
            if section == 'Upgrade notes':
                if not KEY_LIST.match(item):          # listed under "Language keys added"
                    steps.append(item)
            elif '**Upgrade:**' in item:
                bold = re.match(r'\*\*([^*]+)\*\*', item)
                head = bold.group(1) if bold else re.split(r'[:.](?:\s|$)', item, maxsplit=1)[0]
                note = item.split('**Upgrade:**', 1)[1].strip()
                steps.append(head.rstrip('.:') + ': ' + note)
            for found in KEY_LIST.finditer(item):
                for key in re.findall(r'`([A-Z][\w.*{}]+)`', found.group(1)):
                    if key not in keys:
                        keys.append(key)
        if not steps and not keys:
            continue
        text += f'\n## {title.strip()}\n'
        if steps:
            text += '\n### Steps\n\n' + ''.join(f'- {s}\n' for s in steps)
        if keys:
            text += '\n### Language keys added\n\n' + ''.join(f'- `{k}`\n' for k in keys)
    return text


# ---- API reference: public interfaces and registration methods, read from the source ----
# A small brace-aware reader, not a C# parser: it is enough for interface members and
# AddIronNet*/UseIronNet* signatures, which are written one per statement.
def strip_xml(text):
    text = re.sub(r'<see(?:also)? cref="(?:[A-Z]:)?([^"]+)"\s*/>', lambda m: '`' + m.group(1).split('(')[0].split('.')[-1].replace('{', '<').replace('}', '>') + '`', text)
    text = re.sub(r'<see langword="([^"]+)"\s*/>', r'`\1`', text)
    text = re.sub(r'<(?:paramref|typeparamref) name="([^"]+)"\s*/>', r'`\1`', text)
    text = re.sub(r'<c>(.*?)</c>', r'`\1`', text, flags=re.S)
    text = re.sub(r'<[^>]+>', '', text)
    return ' '.join(text.split()).replace('&lt;', '<').replace('&gt;', '>').replace('&amp;', '&')

def summary(doc):
    m = re.search(r'<summary>(.*?)</summary>', '\n'.join(doc), re.S)
    return strip_xml(m.group(1)) if m else ''

def braces(line):
    line = re.sub(r'"(?:[^"\\]|\\.)*"', '""', line)
    line = re.sub(r"'(?:[^'\\]|\\.)'", "''", line)
    line = line.split('//')[0]
    return line.count('{') - line.count('}')

def interfaces(src):
    lines = src.split('\n')
    i, out = 0, []
    while i < len(lines):
        m = re.match(r'\s*public\s+(?:partial\s+)?interface\s+(.+)', lines[i])
        if not m:
            i += 1
            continue
        doc, j = [], i - 1
        while j >= 0 and (lines[j].strip().startswith('///') or lines[j].strip().startswith('[')):
            if lines[j].strip().startswith('///'):
                doc.insert(0, lines[j].strip()[3:])
            j -= 1
        head = m.group(1).split('{')[0].strip().rstrip(';')
        depth, k = braces(lines[i]), i
        if depth == 0 and lines[i].rstrip().endswith(';'):
            out.append((head, summary(doc), []))
            i += 1
            continue
        while depth == 0:
            k += 1
            depth += braces(lines[k])
        members, mdoc, stmt, d = [], [], [], 0
        k += 1
        while k < len(lines) and depth > 0:
            line, s = lines[k], lines[k].strip()
            delta = braces(line)
            if depth + delta <= 0 and d == 0 and not stmt:
                break
            if d == 0 and not stmt:
                if s.startswith('///'):
                    mdoc.append(s[3:]); k += 1; continue
                if not s or s.startswith('//') or (s.startswith('[') and s.endswith(']')) or s.startswith('#'):
                    if not s: mdoc = mdoc if stmt else []
                    k += 1; continue
            stmt.append(s)
            d += delta
            if d <= 0 and (s.endswith(';') or s.endswith('}')):
                text = ' '.join(stmt)
                sig = re.split(r'\s*(?:\{|=>)', text, maxsplit=1)[0].rstrip(';').strip()
                if 'get;' in text or 'get =>' in text or re.search(r'\{\s*get', text):
                    acc = ' { get; set; }' if 'set' in text else (' { get; init; }' if 'init' in text else ' { get; }')
                    sig += acc
                members.append((sig, summary(mdoc)))
                stmt, mdoc, d = [], [], 0
            k += 1
        out.append((head, summary(doc), members))
        i = k + 1
    return out


def fix(sig):
    sig = re.sub(r'^(?:async|virtual|public|static|abstract)\s+', '', sig)
    sig = re.sub(r'^(?:async|virtual|public|static|abstract)\s+', '', sig)
    return sig

def extensions(src):
    lines = src.split('\n'); out = []
    for i, l in enumerate(lines):
        m = re.match(r'\s*public\s+static\s+[^=]*?\b((?:Add|Use|Map|Apply)\w*)\s*(<[^(]*>)?\s*\(\s*this\b', l)
        if not m: continue
        text, k = l.strip(), i
        while text.count('(') > text.count(')'):
            k += 1; text += ' ' + lines[k].strip()
        sig = text[:text.index('(')] + text[text.index('('):]
        depth = 0
        for n, ch in enumerate(sig):
            if ch == '(': depth += 1
            elif ch == ')':
                depth -= 1
                if depth == 0: sig = sig[:n+1]; break
        sig = re.sub(r'^public\s+static\s+', '', sig)
        doc, j = [], i - 1
        while j >= 0 and (lines[j].strip().startswith('///') or lines[j].strip().startswith('[')):
            if lines[j].strip().startswith('///'): doc.insert(0, lines[j].strip()[3:])
            j -= 1
        out.append((sig, summary(doc)))
    return out



def api_reference() -> dict[Path, str]:
    files: dict[Path, str] = {}
    index = ('<!-- Generated from the source by scripts/build-skill.py. -->\n# API by package\n\n'
             'Public interfaces (with their members) and the registration methods (`Add…`, `Use…`, `Map…`,\n'
             '`Apply…`) of each package, with their XML summaries. Most interfaces live in IronNet.Core and are\n'
             'implemented by the package of the same area. Inject the interface; never the implementation.\n\n'
             '| File | Interfaces |\n|---|---|\n')
    for pkg in sorted(p for p in ROOT.glob('IronNet*/') if p.is_dir() and p.name not in ('IronNet', 'IronNet.Tests', 'IronNet.Analyzers')):
        sources = [f for f in sorted(pkg.rglob('*.cs')) if 'bin' not in f.parts and 'obj' not in f.parts]
        ifs = [x for f in sources for x in interfaces(f.read_text(encoding='utf-8'))]
        regs = [x for f in sources for x in extensions(f.read_text(encoding='utf-8'))]
        if not ifs and not regs:
            continue
        text = f'<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->\n# {pkg.name}\n'
        if regs:
            text += '\n## Registration\n\n' + ''.join(f'- `{sig}`' + (f': {d}' if d else '') + '\n' for sig, d in regs)
        for head, about, members in ifs:
            text += f'\n## `{head}`\n\n' + (f'{about}\n\n' if about else '')
            for sig, d in members:
                sig = fix(sig)
                if '(' not in sig and '{' not in sig:
                    sig += ' { get; }'
                text += f'- `{sig}`' + (f': {d}' if d else '') + '\n'
        files[SKILL / 'references' / 'api' / f'{pkg.name}.md'] = text
        names = ', '.join(re.split(r'[\s<:]', h)[0] for h, _, _ in ifs) or 'registration only'
        index += f'| `{pkg.name}.md` | {names} |\n'
    files[SKILL / 'references' / 'api' / 'README.md'] = index
    return files


def version() -> str:
    props = (ROOT / 'Directory.Build.props').read_text(encoding='utf-8')
    return re.search(r'<Version>([^<]+)</Version>', props).group(1)


def expected() -> dict[Path, str]:
    readme = sections((ROOT / 'GUIDE.md').read_text(encoding='utf-8'))
    placed = {title for _, titles in TOPICS.values() for title in titles}
    unplaced = sorted(set(readme) - placed - SKIPPED)
    if unplaced:
        sys.exit('GUIDE.md sections not mapped in scripts/build-skill.py TOPICS: ' + ', '.join(unplaced))

    files: dict[Path, str] = {}
    for name, (heading, titles) in TOPICS.items():
        missing = [t for t in titles if t not in readme]
        if missing:
            sys.exit(f'{name}: GUIDE.md has no section ' + ', '.join(missing))
        text = f'<!-- Generated from GUIDE.md by scripts/build-skill.py; edit the guide, not this file. -->\n# {heading}\n'
        for title in titles:
            text += f'\n## {title}\n\n{readme[title]}\n'
        files[SKILL / 'references' / name] = text

    files[SKILL / 'references' / 'upgrade.md'] = upgrade_guide((ROOT / 'CHANGELOG.md').read_text(encoding='utf-8'))

    files.update(api_reference())

    v = version()
    for path in (ROOT / '.claude-plugin' / 'marketplace.json', ROOT / 'plugins' / 'ironnet' / '.claude-plugin' / 'plugin.json'):
        data = json.loads(path.read_text(encoding='utf-8'))
        if 'plugins' in data:
            for plugin in data['plugins']:
                plugin['version'] = v
        else:
            data['version'] = v
        files[path] = json.dumps(data, indent=2, ensure_ascii=False) + '\n'
    return files


def main() -> None:
    check = '--check' in sys.argv
    stale = []
    for path, text in expected().items():
        current = path.read_text(encoding='utf-8') if path.exists() else None
        if current == text:
            continue
        if check:
            stale.append(str(path.relative_to(ROOT)))
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding='utf-8')
            print('wrote', path.relative_to(ROOT))
    if stale:
        sys.exit('Out of date, run python3 scripts/build-skill.py: ' + ', '.join(stale))


if __name__ == '__main__':
    main()
