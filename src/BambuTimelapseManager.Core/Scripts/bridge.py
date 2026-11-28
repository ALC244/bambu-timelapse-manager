"""Infrastructure queries, allowlisted actions and explicit configuration changes.

Executed in memory in WSL. Existing credentials never leave Linux.
New credentials arrive on stdin only, never in argv, logs or Windows settings.
"""
import json
import fcntl
import hashlib
import os
import re
import signal
import subprocess
import sys
import threading
import tempfile
import time
import uuid
from pathlib import Path
from urllib.parse import quote


def read_env():
    values = {}
    path = Path('.env')
    if path.exists():
        for line in path.read_text(encoding='utf-8-sig').splitlines():
            line = line.strip()
            if not line or line.startswith('#') or '=' not in line:
                continue
            key, value = line.removeprefix('export ').split('=', 1)
            value = value.strip()
            if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
                value = value[1:-1]
            else:
                value = re.split(r'\s+#', value, maxsplit=1)[0].rstrip()
            values[key.strip()] = value
    return values


ENV = read_env()
SECRETS = [v for k, v in ENV.items() if v and re.search(r'(?i)(access.?code|pass|secret|token|key)', k)]


def redact(value):
    if isinstance(value, dict):
        return {k: redact(v) for k, v in value.items()}
    if isinstance(value, list):
        return [redact(v) for v in value]
    if not isinstance(value, str):
        return value
    for secret in SECRETS:
        value = value.replace(secret, '[masque]').replace(quote(secret, safe=''), '[masque]')
    value = re.sub(r'''(?i)(\b(?:ACCESS_CODE|PASSWORD|PASSWD|TOKEN|SECRET|API_KEY)\b["']?\s*[:=]\s*)(?:"[^"]*"|'[^']*'|[^\s,;]+)''', r'\1[masque]', value)
    value = re.sub(r'(?i)(ftps?://)[^\s/@]+:[^\s/@]+@', r'\1[masque]@', value)
    return value


def emit(value):
    print(json.dumps(redact(value), ensure_ascii=True), flush=True)


def run(args, timeout=25, input_text=None):
    result = subprocess.run(args, input=input_text, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                            text=True, encoding='utf-8', errors='replace', timeout=timeout)
    if result.returncode:
        raise RuntimeError(redact(result.stderr.strip()[:1500]) or 'Commande indisponible.')
    if len(result.stdout) > 4_000_000:
        raise RuntimeError('Reponse trop volumineuse : resultat inconnu.')
    return result.stdout


def compose(*args):
    return run(['docker', 'compose', *args], timeout=65 if args and args[0] in ('start', 'stop', 'restart', 'up') else 25)


SERVICES = ('bambu-timelapse-sync', 'bambu-storage-cleanup')
MANAGED = '# Bambu Timelapse Manager - managed override v1\n'


def compose_model():
    model = json.loads(compose('config', '--format', 'json'))
    for service in model.get('services', {}).values():
        for key, value in service.get('environment', {}).items():
            if value and re.search(r'(?i)(access.?code|pass|secret|token|key)', key):
                SECRETS.append(str(value))
    return model


def revision():
    metadata = []
    for name in ('compose.yaml', 'compose.yml', '.env', 'compose.override.yaml', 'compose.override.yml'):
        path = Path(name)
        if path.is_symlink():
            raise RuntimeError('Les fichiers de configuration ne doivent pas etre des liens symboliques.')
        stat = path.stat() if path.exists() else None
        metadata.append((name, (stat.st_mtime_ns, stat.st_size, stat.st_ino) if stat else None))
    # Only file metadata is hashed, never the low-entropy access code.
    return hashlib.sha256(json.dumps(metadata).encode()).hexdigest()


def bindings(model):
    found = []
    for name in SERVICES:
        service = model.get('services', {}).get(name)
        if not service:
            raise RuntimeError('Les deux services attendus doivent exister dans ce projet Compose.')
        volumes = [v for v in service.get('volumes', []) if v.get('target') == '/data']
        if len(volumes) != 1 or volumes[0].get('type') != 'bind':
            raise RuntimeError('Chaque service doit posseder un montage de dossier vers /data.')
        if name == SERVICES[1] and not volumes[0].get('read_only', False):
            raise RuntimeError('Le dossier des sauvegardes du nettoyage doit etre monte en lecture seule.')
        found.append(volumes[0]['source'])
    if found[0] != found[1]:
        raise RuntimeError('Les deux services doivent utiliser le meme dossier de sauvegarde.')
    return found[0]


def configuration():
    before = revision()
    model = compose_model()
    source = bindings(model)
    env = model['services'][SERVICES[0]].get('environment', {})
    if before != revision():
        raise RuntimeError('Configuration modifiee pendant la lecture. Rechargez-la.')
    return {'printerHost': env.get('PRINTER_HOST', ''), 'hasAccessCode': bool(env.get('ACCESS_CODE')),
            'videoDirectory': run(['wslpath', '-w', source]).strip(), 'revision': before}


def atomic_write(path, content):
    descriptor, temporary = tempfile.mkstemp(prefix='.btm-', dir=str(path.parent))
    try:
        with os.fdopen(descriptor, 'wb') as file:
            os.fchmod(file.fileno(), 0o600)
            file.write(content)
            file.flush()
            os.fsync(file.fileno())
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def update_env(text, values):
    remaining = dict(values)
    lines = []
    for line in text.splitlines():
        match = re.match(r'^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=', line)
        if match and match[1] in values:
            if match[1] in remaining:
                value = remaining.pop(match[1])
                lines.append(match[1] + "='" + value.replace("'", "\\'") + "'")
        else:
            lines.append(line)
    for key, value in remaining.items():
        lines.append(key + "='" + value.replace("'", "\\'") + "'")
    return '\n'.join(lines) + '\n'


def configure():
    request = json.loads(sys.stdin.read(16385))
    host = request.get('printerHost', '')
    password = request.get('accessCode', '')
    destination = request.get('videoDirectory', '')
    if password:
        SECRETS.append(password)
    if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9.-]{0,252}', host):
        raise RuntimeError('IP ou nom d\'hote invalide.')
    if password and not re.fullmatch(r'[A-Za-z0-9]{8,64}', password):
        raise RuntimeError('Code d\'acces invalide : 8 a 64 caracteres alphanumeriques requis.')
    if not re.match(r'^[A-Za-z]:[\\/]', destination) or any(ord(c) < 32 for c in destination):
        raise RuntimeError('Choisissez un dossier absolu sur un lecteur Windows local.')
    if not any(Path(p).is_file() for p in ('compose.yaml', 'compose.yml')) or ENV.get('COMPOSE_FILE') or os.getenv('COMPOSE_FILE'):
        raise RuntimeError('La modification guidee exige un compose.yaml ou compose.yml standard, sans COMPOSE_FILE.')
    revision()  # Reject symbolic links before opening any configuration content.
    override = Path('compose.override.yaml')
    if Path('compose.override.yml').exists() or (override.exists() and not override.read_text().startswith(MANAGED)):
        raise RuntimeError('Un override personnalise existe deja : modification automatique refusee.')
    if Path('.btm-config.lock').is_symlink():
        raise RuntimeError('Fichier de verrouillage invalide.')
    with open('.btm-config.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if request.get('revision') != revision():
            raise RuntimeError('La configuration a change depuis son chargement. Rechargez-la avant de continuer.')
        before = compose_model()
        bindings(before)
        cleanup_env = before['services'][SERVICES[1]].get('environment', {})
        sync_env = before['services'][SERVICES[0]].get('environment', {})
        if str(cleanup_env.get('DRY_RUN', '')).lower() != 'true' or str(sync_env.get('KEEP_REMOTE', '')).lower() != 'true':
            raise RuntimeError('Appliquez cette modification uniquement avec DRY_RUN=true et KEEP_REMOTE=true dans les services existants.')
        source = run(['wslpath', '-u', destination]).strip()
        if not source.startswith('/mnt/') or not Path(source).is_dir():
            raise RuntimeError('Le dossier choisi doit deja exister et etre accessible dans WSL sous /mnt/.')
        env_path = Path('.env')
        if not env_path.is_file():
            raise RuntimeError('Le fichier .env existant est requis.')
        previous_env = env_path.read_bytes()
        previous_override = override.read_bytes() if override.exists() else None
        values = {'PRINTER_HOST': host, 'BTM_VIDEO_DIRECTORY_WSL': source}
        if password:
            values['ACCESS_CODE'] = password
        elif not ENV.get('ACCESS_CODE'):
            raise RuntimeError('Saisissez le code d\'acces de l\'imprimante.')
        expected_code = password or ENV['ACCESS_CODE']
        managed = {'services': {name: {'volumes': [{'type': 'bind', 'source': '${BTM_VIDEO_DIRECTORY_WSL}',
                    'target': '/data', 'read_only': name == SERVICES[1]}]} for name in SERVICES}}
        backup_root = Path('.btm-backups')
        if backup_root.is_symlink():
            raise RuntimeError('Repertoire de sauvegarde invalide.')
        backup_root.mkdir(mode=0o700, exist_ok=True)
        backup_root.chmod(0o700)
        backup = backup_root / (time.strftime('%Y%m%d-%H%M%S') + '-' + uuid.uuid4().hex[:8])
        backup.mkdir(mode=0o700)
        atomic_write(backup / '.env', previous_env)
        if previous_override is not None:
            atomic_write(backup / 'compose.override.yaml', previous_override)
        attempted = False
        def interrupted(*_):
            raise RuntimeError('Application de la configuration interrompue.')
        old_handler = signal.signal(signal.SIGTERM, interrupted)
        try:
            atomic_write(env_path, update_env(previous_env.decode('utf-8-sig'), values).encode())
            atomic_write(override, (MANAGED + json.dumps(managed, indent=2) + '\n').encode())
            after = compose_model()
            if bindings(after) != source:
                raise RuntimeError('Le dossier effectif ne correspond pas au dossier demande.')
            for name in SERVICES:
                effective = after['services'][name].get('environment', {})
                if effective.get('PRINTER_HOST') != host or effective.get('ACCESS_CODE') != expected_code:
                    raise RuntimeError('Le Compose doit utiliser PRINTER_HOST et ACCESS_CODE depuis le .env, sans valeur imposee ailleurs.')
            if after['services'][SERVICES[1]].get('environment', {}).get('DRY_RUN') != cleanup_env.get('DRY_RUN'):
                raise RuntimeError('Le mode de nettoyage a change : application refusee.')
            attempted = True
            compose('up', '-d', '--no-build', '--no-deps', '--pull', 'never', *SERVICES)
        except Exception:
            atomic_write(env_path, previous_env)
            if previous_override is None:
                override.unlink(missing_ok=True)
            else:
                atomic_write(override, previous_override)
            if attempted:
                try:
                    compose('up', '-d', '--no-build', '--no-deps', '--pull', 'never', *SERVICES)
                except Exception:
                    raise RuntimeError('Configuration restauree. Verifiez les services Docker ; leur restauration automatique a echoue.') from None
            raise RuntimeError('Application impossible. Configuration precedente restauree ; verifiez les prerequis et rechargez-la.') from None
        finally:
            signal.signal(signal.SIGTERM, old_handler)
        return {'message': 'Configuration appliquee aux deux services. Les anciennes videos n\'ont pas ete deplacees.'}


def status():
    try:
        version = run(['docker', 'info', '--format', '{{.ServerVersion}}'], timeout=12).strip()
    except Exception as error:
        return {'dockerAvailable': False, 'error': redact(str(error))}
    raw = compose('ps', '--all', '--format', 'json')
    ids = compose('ps', '--all', '--quiet').split()
    metadata = []
    if ids:
        # The full inspect result stays in Linux memory. Only these fields cross WSL.
        for container in json.loads(run(['docker', 'inspect', *ids])):
            config = container.get('Config', {})
            env = dict(x.split('=', 1) for x in config.get('Env', []) if '=' in x)
            service = config.get('Labels', {}).get('com.docker.compose.service', '')
            metadata.append({'service': service,
                             'startedAt': container.get('State', {}).get('StartedAt'),
                             'dryRun': env.get('DRY_RUN') if service == 'bambu-storage-cleanup' else None,
                             'printerHost': env.get('PRINTER_HOST', '')})
    return {'dockerAvailable': True, 'dockerVersion': version, 'composeJson': raw,
            'metadata': metadata, 'printerHost': ENV.get('PRINTER_HOST', '')}


def curl_listing(path, mlsd=True, max_time=25):
    host = ENV.get('PRINTER_HOST', '')
    password = ENV.get('ACCESS_CODE', '')
    if not host or not password:
        raise RuntimeError('PRINTER_HOST ou ACCESS_CODE absent du fichier .env dans WSL.')
    if not re.fullmatch(r'[A-Za-z0-9.-]+', host) or any(x in password for x in '\r\n\x00'):
        raise RuntimeError('Configuration FTPS invalide.')
    escaped = password.replace('\\', '\\\\').replace('"', '\\"')
    # --disable ignores user curlrc; --config - receives the password on stdin.
    args = ['curl', '--disable', '--silent', '--show-error', '--fail', '--insecure',
            '--connect-timeout', '8', '--max-time', str(max_time), '--config', '-',
            '--url', 'ftps://' + host + ':990' + quote(path, safe='/')]
    if mlsd:
        args.extend(['--request', 'MLSD'])
    return run(args, timeout=max_time + 3, input_text='user = "bblp:' + escaped + '"\n')


def listing(path, max_time=25):
    try:
        return curl_listing(path, True, max_time)
    except RuntimeError:
        return curl_listing(path, False, max_time)


def storage():
    return {'listing': listing('/timelapse/')}


def parse_listing(text):
    for line in text.splitlines():
        if not line.strip() or line.startswith('total '):
            continue
        match = re.match(r'^((?:[\w.-]+=[^;]*;)+) (.+)$', line)
        if match:
            facts = dict(p.split('=', 1) for p in match[1].split(';') if p)
            kind = facts.get('type', '').lower()
            if kind in ('cdir', 'pdir') or 'slink' in kind:
                continue
            if kind not in ('file', 'dir') or (kind == 'file' and 'size' not in facts):
                raise RuntimeError('Listing MLSD incomplet.')
            yield match[2], kind == 'dir', int(facts.get('size', 0))
        else:
            fields = line.split(maxsplit=8)
            if len(fields) != 9 or fields[0][0] not in '-dl' or not fields[4].isdigit():
                raise RuntimeError('Format de listing FTPS non reconnu.')
            if fields[0][0] != 'l':
                yield fields[8], fields[0][0] == 'd', int(fields[4])


def estimate():
    pending, seen = ['/'], set()
    total, files, directories = 0, 0, 0
    complete = True
    deadline = time.monotonic() + 55
    while pending:
        if time.monotonic() >= deadline or len(seen) >= 1000 or files >= 100000:
            complete = False
            break
        path = pending.pop()
        if path in seen:
            continue
        seen.add(path)
        try:
            for name, is_dir, size in parse_listing(listing(path, max_time=8)):
                if name in ('.', '..') or '/' in name or '\x00' in name:
                    continue
                if is_dir:
                    pending.append(path + name + '/')
                else:
                    total += size
                    files += 1
            directories += 1
        except Exception:
            complete = False
    if not directories:
        raise RuntimeError('Aucun repertoire accessible. Estimation inconnue.')
    return {'bytes': total, 'files': files, 'directories': directories, 'complete': complete,
            'error': None if complete else 'Parcours partiel : limites atteintes ou repertoires inaccessibles.'}


def logs():
    child = subprocess.Popen(['docker', 'compose', 'logs', '--follow', '--tail=100', '--timestamps', '--no-color'],
                             stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                             encoding='utf-8', errors='replace', start_new_session=True)

    def stop(*_):
        try:
            os.killpg(child.pid, signal.SIGTERM)
        except ProcessLookupError:
            pass

    def watch_parent():
        try:
            sys.stdin.read()
        finally:
            stop()

    signal.signal(signal.SIGTERM, stop)
    signal.signal(signal.SIGINT, stop)
    threading.Thread(target=watch_parent, daemon=True).start()
    try:
        for line in child.stdout:
            print(redact(line[:16384].rstrip()), flush=True)
    finally:
        stop()
        try:
            child.wait(timeout=3)
        except subprocess.TimeoutExpired:
            os.killpg(child.pid, signal.SIGKILL)
    return child.returncode


def main():
    action = sys.argv[1] if len(sys.argv) == 2 else ''
    actions = {'start': ('start',), 'stop': ('stop',), 'restart': ('restart',),
               'sync': ('restart', 'bambu-timelapse-sync'),
               'check': ('restart', 'bambu-storage-cleanup')}
    if action == 'logs':
        return logs()
    if action == 'status':
        emit(status())
    elif action == 'discover':
        candidate = Path.home() / 'docker' / 'bambu-timelapse-sync'
        emit({'composeDirectory': str(candidate) if any((candidate / p).is_file() for p in ('compose.yaml', 'compose.yml')) else None})
    elif action == 'configuration':
        emit(configuration())
    elif action == 'configure':
        emit(configure())
    elif action == 'storage':
        emit(storage())
    elif action == 'estimate':
        emit(estimate())
    elif action in actions:
        # Existing containers only; never up/build/down/config/env editing.
        emit({'message': compose(*actions[action]).strip() or 'Commande terminee.'})
    else:
        raise RuntimeError('Operation non autorisee.')
    return 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except Exception as error:
        emit({'error': redact(str(error))[:1500], 'kind': type(error).__name__})
        sys.exit(1)
