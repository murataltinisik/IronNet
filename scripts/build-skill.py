#!/usr/bin/env python3
"""Regenerates the Claude skill's README-derived references and plugin versions.

The skill's guide (SKILL.md, conventions, pitfalls, examples) is written by hand;
the API references are cut from README.md and the upgrade guide from CHANGELOG.md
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

# README '## ' section -> reference file. A new section must be placed here,
# otherwise the build fails: a feature the skill does not know is silently missing.
TOPICS = {
    'setup.md': ('Packages, setup and configuration',
                 ['Packages', 'Quick start', 'Configuration', 'Language keys']),
    'pipeline.md': ('Request pipeline, attributes, validation and analyzers',
                    ['The request pipeline', 'Validation messages', 'Analyzers']),
    'data.md': ('Data: filtering, paging, events, encryption, history, tenants, search, import/export',
                ['Filtering, sorting and specifications', 'Domain events and the outbox', 'Field encryption',
                 'Change history', 'Multi-tenancy', 'Full-text search', 'Workflows and approvals',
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
    'files.md': ('Files: storage, upload checks, images',
                 ['Cloud storage', 'Upload checks', 'Images']),
    'turkiye.md': ('Turkey: TCKN/VKN/IBAN, money and TCMB rates, payments, e-invoices',
                   ['Turkish values', 'Money and exchange rates', 'Payments (iyzico, PayTR, Stripe)',
                    'E-invoices (e-Fatura, e-Arşiv)']),
    'testing.md': ('Testing with IronNetTestHost', ['Testing']),
}
# Sections for people working on IronNet itself, not for its users.
SKIPPED = {'Development'}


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


def version() -> str:
    props = (ROOT / 'Directory.Build.props').read_text(encoding='utf-8')
    return re.search(r'<Version>([^<]+)</Version>', props).group(1)


def expected() -> dict[Path, str]:
    readme = sections((ROOT / 'README.md').read_text(encoding='utf-8'))
    placed = {title for _, titles in TOPICS.values() for title in titles}
    unplaced = sorted(set(readme) - placed - SKIPPED)
    if unplaced:
        sys.exit('README sections not mapped in scripts/build-skill.py TOPICS: ' + ', '.join(unplaced))

    files: dict[Path, str] = {}
    for name, (heading, titles) in TOPICS.items():
        missing = [t for t in titles if t not in readme]
        if missing:
            sys.exit(f'{name}: README has no section ' + ', '.join(missing))
        text = f'<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->\n# {heading}\n'
        for title in titles:
            text += f'\n## {title}\n\n{readme[title]}\n'
        files[SKILL / 'references' / name] = text

    files[SKILL / 'references' / 'upgrade.md'] = upgrade_guide((ROOT / 'CHANGELOG.md').read_text(encoding='utf-8'))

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
            path.write_text(text, encoding='utf-8')
            print('wrote', path.relative_to(ROOT))
    if stale:
        sys.exit('Out of date, run python3 scripts/build-skill.py: ' + ', '.join(stale))


if __name__ == '__main__':
    main()
