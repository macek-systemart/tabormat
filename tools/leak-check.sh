#!/usr/bin/env bash
# Usage: leak-check.sh --export DIRECTORY | --git DIRECTORY [--history]   [--no-denylist]
# Rules: LEAK_DENYLIST (nonempty, multiline), otherwise DIRECTORY/.leak-denylist.
# --no-denylist (only explicitly, e.g. CI of a pull request from a fork, which gets no secrets) skips the rules and the author and runs
# gitleaks and trufflehog alone; a missing denylist without it still fails.
# One fixed string per line, # comments, plus author=Full Name. Every name
# component must also be covered by a rule; only that exact full name is exempt
# (LICENSE and README.md). allow=TOKEN masks an exact public token that contains a
# rule everywhere (e.g. account/repository of a public repository rather than the
# bare account, so its other repositories stay findings), only as a whole name: a
# word, dash or dot and word next to it (account/repository-internal, x-account)
# keeps it a finding, a .git suffix does not; it never equals a rule or holds the
# author name.
# --git scans tracked and untracked, not ignored files (a working checkout with build outputs passes); --export scans
# every regular file in a non-Git directory. Symlinks and special files fail.
# --history additionally scans every reachable commit's tree and commit message. Every check looks at one file alone, so a file that
# an earlier commit already had on the same path with the same content is scanned once, not in every commit again.
# Exceptions for exact made-up values come from DIRECTORY (also for --history): .gitleaks.toml (all default rules
# plus allowlists of whole values, ^literal$ regexes) and .trufflehog-allowlist (lines DETECTOR VALUE, exact Raw).
# Anything else in them fails the check, and gitleaks never picks a configuration up from the scanned tree.
# Requires python3 (3.11+), git, gitleaks and trufflehog. No network verification/update.
set -u
if ! command -v python3 >/dev/null 2>&1; then
    printf '%s\n' 'checker:0:missing-python3' >&2
    exit 1
fi
exec python3 -I - "$@" <<'PY'
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
from pathlib import Path

# Exceptions can contain scanner output or source paths. Never print tracebacks.
sys.excepthook = lambda *_: print('checker:0:internal-error', file=sys.stderr)
try:
    import tomllib
except ImportError:
    print('checker:0:missing-python-3.11', file=sys.stderr)
    raise SystemExit(1)
os.environ['GIT_NO_LAZY_FETCH'] = '1'
os.environ['GIT_CONFIG_COUNT'] = '1'
os.environ['GIT_CONFIG_KEY_0'] = 'core.fsmonitor'
os.environ['GIT_CONFIG_VALUE_0'] = 'false'


def fail(rule):
    print('checker:0:' + rule, file=sys.stderr)
    raise SystemExit(1)


def run(args, cwd=None, env=None):
    try:
        return subprocess.run(args, cwd=cwd, env=env, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, check=False)
    except (OSError, ValueError):
        fail('command-error')


def git(root, *args):
    result = run(['git', '-C', str(root), *args])
    if result.returncode:
        fail('git-error')
    return result.stdout


args = sys.argv[1:]
no_denylist = bool(args) and args[-1] == '--no-denylist'
if no_denylist:
    args = args[:-1]
if len(args) not in (2, 3) or args[0] not in ('--export', '--git') or (len(args) == 3 and (args[0] != '--git' or args[2] != '--history')):
    fail('usage')
mode, source = args[:2]
history = len(args) == 3
root = Path(source).resolve()
if not root.is_dir():
    fail('invalid-directory')
for command in ('git', 'gitleaks', 'trufflehog'):
    if not shutil.which(command):
        fail('missing-' + command)

try:
    rules_text = os.environ.get('LEAK_DENYLIST', '')
    if no_denylist:
        print('checker:0:warning-denylist-skipped', file=sys.stderr)
        rules_text = None
    elif not rules_text:
        denylist_path = root / '.leak-denylist'
        if denylist_path.is_symlink():
            fail('invalid-denylist')
        rules_text = denylist_path.read_text(encoding='utf-8')
except (OSError, UnicodeError):
    fail('missing-denylist')
rules = []
allows = []
author = None
for line in (rules_text or '').splitlines():
    line = line.strip()
    if not line or line.startswith('#'):
        continue
    if line.startswith('author='):
        if author is not None or not line[7:].strip():
            fail('invalid-denylist')
        author = line[7:].strip()
    elif line.startswith('allow='):
        if not line[6:].strip():
            fail('invalid-denylist')
        allows.append(line[6:].strip())
    else:
        rules.append(line)
if rules_text is not None and (not rules or not author or len(author.split()) < 2 or any(
    not any(rule.casefold() in part.casefold() for rule in rules)
    for part in author.split()
)):
    fail('invalid-denylist')
if any(
    any(allowed.casefold() == rule.casefold() for rule in rules)
    or author.casefold() in allowed.casefold()
    for allowed in allows
):
    fail('invalid-denylist')

if mode == '--git':
    top = git(root, 'rev-parse', '--show-toplevel').decode('utf-8', 'strict').strip()
    if Path(top).resolve() != root:
        fail('not-git-root')
    partial = run(['git', '-C', str(root), 'config', '--get-regexp', r'^(extensions\.partialclone|remote\..*\.promisor)$'])
    if partial.returncode != 1:
        fail('partial-or-invalid-git-config')
    if history and git(root, 'rev-parse', '--is-shallow-repository').strip() != b'false':
        fail('shallow-history')
    if b'.leak-denylist' in git(root, 'ls-files', '-z').split(b'\0'):
        fail('tracked-denylist')
    # Everything that can be committed: tracked files and untracked files git does not ignore. Ignored files (build outputs,
    # node_modules, .leak-denylist) never reach a commit, so a working checkout passes without cleaning them.
    tracked = [p for p in git(root, 'ls-files', '-z', '--cached', '--others', '--exclude-standard').split(b'\0')
               if p and p != b'.leak-denylist']
else:
    if run(['git', '-C', str(root), 'rev-parse', '--show-toplevel']).returncode == 0:
        fail('export-inside-git')
    tracked = None

findings = False

def report(path, line, rule):
    global findings
    findings = True
    # Paths may contain controls or newlines; never let them create fake records.
    path = str(path).encode('unicode_escape').decode('ascii')
    if not re.fullmatch(r'[A-Za-z0-9_.-]{1,100}', str(rule)):
        rule = 'invalid-rule-id'
    print(f'{path}:{line}:{rule}')


def check_path(relative):
    path = Path(relative)
    if path.is_absolute() or '..' in path.parts or any(p in ('.git', '.mcp.json', '.env') or p.startswith('.env.') for p in path.parts):
        fail('forbidden-path')
    if any(rule.casefold() in str(path).casefold() for rule in rules):
        report(path.as_posix(), 0, 'denylist-path')
        fail('forbidden-path')


def copy_tree(destination):
    if tracked is not None:
        paths = [os.fsdecode(p) for p in tracked if p]
    else:
        paths = []
        for base, dirs, files in os.walk(root, followlinks=False, onerror=lambda _: fail('read-error')):
            for name in dirs + files:
                relative = os.path.relpath(os.path.join(base, name), root)
                if relative == '.leak-denylist':
                    continue
                check_path(relative)
                if Path(base, name).is_symlink():
                    fail('unsupported-file')
            paths.extend(os.path.relpath(os.path.join(base, f), root) for f in files if os.path.relpath(os.path.join(base, f), root) != '.leak-denylist')
    for relative in paths:
        check_path(relative)
        src = root / relative
        try:
            if not stat.S_ISREG(src.lstat().st_mode) or any((root / p).is_symlink() for p in Path(relative).parents if str(p) != '.'):
                fail('unsupported-file')
            target = destination / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(src, target)
        except OSError:
            fail('copy-error')


# A regex of a gitleaks exception is one whole literal value: ^…$ around characters that are not regex syntax,
# or a backslash before a character that is not a letter or digit.
LITERAL = re.compile(r'(?:[^\\.^$*+?()\[\]{}|]|\\[^A-Za-z0-9])+')


def gitleaks_config(tmp):
    path = root / '.gitleaks.toml'
    text = '[extend]\nuseDefault = true\n'
    if path.is_symlink() or (path.exists() and not path.is_file()):
        fail('invalid-gitleaks-config')
    if path.exists():
        try:
            text = path.read_text(encoding='utf-8')
            config = tomllib.loads(text)
        except (OSError, UnicodeError, tomllib.TOMLDecodeError):
            fail('invalid-gitleaks-config')
        allowlists = config.get('allowlists', [])
        valid = (not set(config) - {'title', 'extend', 'allowlists'} and config.get('extend') == {'useDefault': True}
                 and isinstance(allowlists, list))
        for allowlist in allowlists if valid else []:
            rules = allowlist.get('targetRules') if isinstance(allowlist, dict) else None
            regexes = allowlist.get('regexes') if isinstance(allowlist, dict) else None
            valid = valid and (
                not set(allowlist) - {'description', 'targetRules', 'regexTarget', 'regexes'}
                and allowlist.get('regexTarget', 'secret') == 'secret'
                and isinstance(rules, list) and bool(rules) and all(isinstance(r, str) and r for r in rules)
                and isinstance(regexes, list) and bool(regexes)
                and all(isinstance(r, str) and r.startswith('^') and r.endswith('$') and LITERAL.fullmatch(r[1:-1]) for r in regexes))
        if not valid:
            fail('invalid-gitleaks-config')
    target = tmp / 'gitleaks.toml'
    try:
        target.write_text(text, encoding='utf-8')
    except OSError:
        fail('scanner-error')
    return target


def trufflehog_allowlist():
    path = root / '.trufflehog-allowlist'
    if path.is_symlink() or (path.exists() and not path.is_file()):
        fail('invalid-trufflehog-allowlist')
    if not path.exists():
        return frozenset()
    try:
        text = path.read_text(encoding='utf-8')
    except (OSError, UnicodeError):
        fail('invalid-trufflehog-allowlist')
    allowed = set()
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith('#'):
            continue
        parts = line.split()
        if len(parts) != 2 or not re.fullmatch(r'[A-Za-z0-9]+', parts[0]):
            fail('invalid-trufflehog-allowlist')
        allowed.add((parts[0], parts[1]))
    return frozenset(allowed)


# An allowed token is masked only as a whole name (GitHub names hold letters, digits, _, - and .): not next to a word character or
# a dash, nor to a dot joined to one (account/repository.internal, x.account), except the .git suffix of a clone address.
ALLOW_START = r'(?<![\w-])(?<![\w-]\.)'
ALLOW_END = r'(?![\w-])(?!\.(?!git(?![\w-]))[\w-])'


def scan(tree, tmp):
    for base, dirs, files in os.walk(tree, onerror=lambda _: fail('read-error')):
        for filename in files:
            path = Path(base, filename)
            relative = path.relative_to(tree).as_posix()
            try:
                text = path.read_bytes().decode('utf-8', 'replace')
            except OSError:
                fail('read-error')
            if author and relative in ('LICENSE', 'README.md'):
                text = re.sub(r'(?<!\w)' + re.escape(author) + r'(?!\w)', lambda m: ' ' * len(m.group()), text, flags=re.IGNORECASE)
            for allowed in allows:
                text = re.sub(ALLOW_START + re.escape(allowed) + ALLOW_END, lambda m: ' ' * len(m.group()), text, flags=re.IGNORECASE)
            for number, line in enumerate(text.splitlines(), 1):
                # A rule also matches its regex-escaped form (`name\.cz`, `a\/b`) in tests and configuration: the line is checked once more
                # without backslashes.
                folded = line.casefold()
                unescaped = folded.replace('\\', '')
                for index, rule in enumerate(rules, 1):
                    if rule.casefold() in folded or rule.casefold() in unescaped:
                        report(relative, number, 'denylist-' + str(index))

    env = os.environ.copy()
    for key in ('GITLEAKS_CONFIG', 'GITLEAKS_CONFIG_TOML', 'GITLEAKS_REPORT_PATH', 'TRUFFLEHOG_CONFIG'):
        env.pop(key, None)
    env['GITLEAKS_DISABLE_UPDATE_CHECK'] = 'true'
    output = tmp / 'gitleaks.json'
    try:
        (tmp / 'no-ignore').touch()
        output.unlink(missing_ok=True)
    except OSError:
        fail('scanner-error')
    result = run(['gitleaks', 'detect', '--source', str(tree), '--config', str(gitleaks_toml), '--no-git', '--no-banner', '--exit-code', '1', '--report-format', 'json', '--report-path', str(output), '--ignore-gitleaks-allow', '--gitleaks-ignore-path', str(tmp / 'no-ignore')], cwd=tmp, env=env)
    if result.returncode not in (0, 1) or not output.is_file():
        fail('gitleaks-error')
    try:
        data = json.loads(output.read_text(encoding='utf-8'))
        if not isinstance(data, list) or (result.returncode == 1 and not data) or (result.returncode == 0 and data):
            raise ValueError()
        for item in data:
            path = Path(item['File'])
            if path.is_absolute():
                path = path.relative_to(tree)
            if '..' in path.parts or not isinstance(item['StartLine'], int) or item['StartLine'] < 1:
                raise ValueError()
            report(path.as_posix(), item['StartLine'], 'gitleaks-' + item['RuleID'])
    except (OSError, ValueError, TypeError, KeyError, json.JSONDecodeError):
        fail('gitleaks-report-error')

    try:
        with (tmp / 'trufflehog.jsonl').open('wb') as out, (tmp / 'trufflehog.err').open('wb') as err:
            result = subprocess.run(['trufflehog', 'filesystem', '--no-verification', '--no-update', '--json', str(tree)], cwd=tmp, env=env, stdout=out, stderr=err, check=False)
    except OSError:
        fail('trufflehog-error')
    if result.returncode != 0:
        fail('trufflehog-error')
    try:
        for raw in (tmp / 'trufflehog.jsonl').read_bytes().splitlines():
            item = json.loads(raw)
            metadata = item['SourceMetadata']['Data']['Filesystem']
            path = Path(metadata['file'])
            if path.is_absolute():
                path = path.relative_to(tree)
            line = metadata['line']
            if '..' in path.parts or not isinstance(line, int) or line < 1:
                raise ValueError()
            detector, raw = item['DetectorName'], item.get('Raw')
            if not isinstance(detector, str) or not isinstance(raw, str):
                raise ValueError()
            if (detector, raw) in trufflehog_allowed:
                continue
            report(path.as_posix(), line, 'trufflehog-' + detector)
    except (ValueError, TypeError, KeyError, json.JSONDecodeError):
        fail('trufflehog-report-error')


with tempfile.TemporaryDirectory(prefix='leak-check-') as name:
    tmp = Path(name)
    os.chmod(tmp, 0o700)
    tree = tmp / 'tree'
    tree.mkdir()
    gitleaks_toml = gitleaks_config(tmp)
    trufflehog_allowed = trufflehog_allowlist()
    copy_tree(tree)
    scan(tree, tmp)
    if history:
        commits = git(root, 'rev-list', '--all').splitlines()
        if not commits:
            fail('empty-history')
        scanned = set()
        for commit in commits:
            shutil.rmtree(tree)
            tree.mkdir()
            try:
                entries = git(root, 'ls-tree', '-rz', '--full-tree', commit.decode('ascii'))
                for entry in entries.split(b'\0'):
                    if not entry:
                        continue
                    metadata, raw_path = entry.split(b'\t', 1)
                    mode_bits, kind, object_id = metadata.split(b' ')
                    if mode_bits not in (b'100644', b'100755') or kind != b'blob':
                        fail('unsupported-history-file')
                    path = os.fsdecode(raw_path)
                    check_path(path)
                    if path == '.leak-denylist':
                        fail('tracked-denylist')
                    if (raw_path, object_id) in scanned:
                        continue
                    scanned.add((raw_path, object_id))
                    dest = tree / path
                    dest.parent.mkdir(parents=True, exist_ok=True)
                    dest.write_bytes(git(root, 'cat-file', 'blob', object_id.decode('ascii')))
                message = git(root, 'show', '-s', '--format=%B', commit.decode('ascii'))
                meta = tree / '.leak-check-history-message'
                if meta.exists():
                    fail('history-path-collision')
                meta.write_bytes(message)
            except (OSError, ValueError):
                fail('history-error')
            scan(tree, tmp)

sys.exit(1 if findings else 0)
PY
