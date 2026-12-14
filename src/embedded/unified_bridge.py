import os, sys, json, time, threading, logging, winreg
import math
import socket
from pathlib import Path
home=Path(os.environ['UNIFIED_DATA']); session=Path(os.environ['UNIFIED_SESSION'])
home.mkdir(parents=True,exist_ok=True)
sys.stdout=sys.stderr=open(home/'python.log','a',encoding='utf-8',buffering=1)
sys.argv=['unified']
sys.path.insert(0,os.environ['PYTHONHOME'])
import utils.tray_common as common
from proxy import __version__, coerce_domain_list
import proxy.tg_ws_proxy as engine
from ui.settings import validate_settings, prepare_settings
from ui.i18n import set_language
from utils.update_check import run_check, get_status
from utils.logging_setup import set_verbose_logging
import unified_connectivity as connectivity
common.APP_DIR=home; common.CONFIG_FILE=home/'telegram.json'; common.LOG_FILE=home/'telegram.log'
config=common.load_config(); common.bootstrap(config)
error=''; quitting=False
RUN_KEY=r'Software\Microsoft\Windows\CurrentVersion\Run'
RUN_NAME=os.environ.get('UNIFIED_AUTOSTART_NAME','ZapretTGUnified')
def autostart_command(): return '"'+os.environ['UNIFIED_EXE']+'" --tray'
def read_autostart():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER,RUN_KEY) as key:
            value=winreg.QueryValueEx(key,RUN_NAME)[0].strip()
            return value in (autostart_command(),'"'+os.environ['UNIFIED_EXE']+'"')
    except FileNotFoundError: return False
def set_autostart(enabled):
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER,RUN_KEY) as key:
        if enabled: winreg.SetValueEx(key,RUN_NAME,0,winreg.REG_SZ,autostart_command())
        else:
            try: winreg.DeleteValue(key,RUN_NAME)
            except FileNotFoundError: pass

# Preserve existing opt-in while migrating older Run entries to hidden startup.
if read_autostart(): set_autostart(True)
def atomic_json(path,value):
    temp=path.with_name(path.name+'.tmp')
    temp.write_text(json.dumps(value,ensure_ascii=False,indent=2),encoding='utf-8')
    for attempt in range(20):
        try:
            os.replace(temp,path)
            return
        except PermissionError:
            if attempt==19: raise
            time.sleep(.01*(attempt+1))
def on_error(value):
    global error
    error=str(value)
def reply(command,ok=True,**values):
    atomic_json(session/('reply-'+command['id']+'.json'),dict(ok=ok,**values))
def is_running(): return bool(common._proxy_thread and common._proxy_thread.is_alive())
def state():
    cfg=dict(config);cfg['autostart']=read_autostart()
    atomic_json(session/'status.json',dict(running=is_running(),error='' if is_running() else error,
        host=config['host'],port=config['port'],url=common.tg_proxy_url(config),config=cfg,version=__version__,update=get_status(),tests=connectivity.snapshot()))
def check_version(command=None):
    run_check(__version__)
    if command: reply(command,update=get_status())
TOGGLE_SETTINGS = frozenset({
    "cfproxy", "h2", "cfproxy_user_domain_enabled", "cfproxy_worker_enabled", "verbose", "no_secure",
})
NUMBER_SETTINGS = frozenset({"buf_kb", "pool_size", "log_max_mb"})
CONNECTION_SETTINGS = frozenset({"host", "port", "secret", "dc_ip"})
DOMAIN_SETTINGS = frozenset({"cfproxy_user_domain", "cfproxy_worker_domain"})


def setting_value(key, raw):
    if key in TOGGLE_SETTINGS and isinstance(raw, bool):
        return raw
    if key in DOMAIN_SETTINGS and isinstance(raw, str):
        return coerce_domain_list(raw)
    if key in NUMBER_SETTINGS and isinstance(raw, str):
        try:
            number = float(raw.strip().replace(",", "."))
            if not math.isfinite(number) or number < 0:
                raise ValueError()
            if key == "log_max_mb":
                return number
            if number.is_integer():
                return int(number)
        except (ValueError, OverflowError):
            pass
        raise ValueError("Введите допустимое число.")
    if key in CONNECTION_SETTINGS and isinstance(raw, str):
        form = {name: str(config[name]) for name in CONNECTION_SETTINGS | NUMBER_SETTINGS}
        dc_ip = config["dc_ip"]
        form["dc_ip"] = dc_ip if isinstance(dc_ip, str) else "\n".join(dc_ip)
        form[key] = raw
        normalized = validate_settings(form, common.DEFAULT_CONFIG)
        if isinstance(normalized, str):
            raise ValueError(normalized)
        return normalized[key]
    raise ValueError("Неизвестная настройка Telegram.")


def change_logging(cfg):
    for handler in list(logging.getLogger().handlers):
        logging.getLogger().removeHandler(handler)
        handler.close()
    common.setup_logging(cfg.get("verbose", False), cfg.get("log_max_mb", 5))


def wait_for_proxy(cfg):
    deadline = time.monotonic() + 8
    while time.monotonic() < deadline:
        if error:
            raise OSError(error)
        server = engine._server_instance
        if server and server.is_serving() and any(
            sock.getsockname()[1] == cfg["port"] for sock in server.sockets
        ):
            return
        if not is_running():
            break
        time.sleep(0.05)
    raise OSError(error or "Прокси не открыл порт после перезапуска.")


def start_and_verify(cfg):
    global error
    error = ""
    common.start_proxy(cfg, on_error)
    wait_for_proxy(cfg)


def check_listener(cfg, previous, was_running):
    if was_running and cfg["port"] == previous["port"]:
        return
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
        listener.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        listener.bind((cfg["host"], cfg["port"]))


def apply_setting(command):
    global config, error
    values = command["values"]
    key = values["key"]
    updated = setting_value(key, values["value"])
    previous = config
    change = prepare_settings(previous, {key: updated}, common.DEFAULT_CONFIG)
    if not change.changed_keys:
        reply(command, message="Настройка уже применена.", config=config)
        return

    was_running = is_running()
    previous_error = error
    restart = change.requires_restart and key != "log_max_mb" and (was_running or bool(previous_error))
    if restart and (not was_running or key in {"host", "port"}):
        check_listener(change.config, previous, was_running)

    stopped = False
    if restart and was_running:
        common.stop_proxy()
        if is_running():
            raise OSError("Движок Telegram ещё останавливается. Повторите изменение.")
        stopped = True

    try:
        if key == "verbose":
            set_verbose_logging(updated)
        elif key == "log_max_mb":
            change_logging(change.config)

        if restart:
            start_and_verify(change.config)
        atomic_json(common.CONFIG_FILE, change.config)
    except Exception as failure:
        if key == "verbose":
            set_verbose_logging(previous["verbose"])
        elif key == "log_max_mb":
            change_logging(previous)
        if restart:
            common.stop_proxy()
            if stopped:
                try:
                    if is_running():
                        raise OSError("Движок ещё останавливается.")
                    start_and_verify(previous)
                except Exception as recovery:
                    raise OSError(f"{failure} Не удалось снова запустить прокси с прежними настройками: {recovery}") from failure
            else:
                error = previous_error
        raise

    config = change.config
    message = "Настройка сохранена."
    if restart:
        message = "Настройка применена. Движок Telegram запущен."
    reply(command, message=message, config=config)


def save(command):
    global config,error
    validated=validate_settings(command['values'],common.DEFAULT_CONFIG)
    if isinstance(validated,str): raise ValueError(validated)
    change=prepare_settings(config,validated,common.DEFAULT_CONFIG)
    was_running=is_running();retry_failed_start=bool(error);old_autostart=read_autostart()
    try:
        set_autostart(bool(change.config.get('autostart',False)))
        atomic_json(common.CONFIG_FILE,change.config)
    except Exception:
        set_autostart(old_autostart);raise
    config=change.config;set_language(config.get('language','ru'))
    if change.requires_restart:
        if was_running: common.stop_proxy()
        for handler in list(logging.getLogger().handlers): logging.getLogger().removeHandler(handler);handler.close()
        common.setup_logging(config.get('verbose',False),config.get('log_max_mb',5));error=''
        if was_running or retry_failed_start: common.start_proxy(config,on_error)
    reply(command,message='Настройки сохранены.'+(' Прокси перезапущен.' if change.requires_restart and was_running else ''),config=config)
common.start_proxy(config,on_error)
if config.get('check_updates',True): threading.Thread(target=check_version,daemon=True).start()
while not quitting:
    for path in sorted(session.glob('command-*.json')):
        command=None
        try:
            command=json.loads(path.read_text(encoding='utf-8'));path.unlink();action=command['action']
            if action=='quit': common.stop_proxy();quitting=True;break
            elif action=='start': error='';common.start_proxy(config,on_error)
            elif action=='stop': common.stop_proxy();error=''
            elif action=='restart': error='';common.restart_proxy(config,on_error)
            elif action=='apply-setting':
                try:
                    apply_setting(command)
                except (ValueError, OSError) as exc:
                    reply(command,False,message=str(exc),config=config)
                except Exception as exc:
                    logging.exception('Telegram setting could not be applied')
                    reply(command,False,message=str(exc),config=config)
            elif action=='save-settings': save(command)
            elif action=='save-interface':
                values=command.get('values') or {};language=values.get('language');appearance=values.get('appearance')
                if language not in ('ru','en') or appearance not in ('auto','light','dark'): raise ValueError('Неизвестный язык или тема.')
                updated=dict(config,language=language,appearance=appearance)
                atomic_json(common.CONFIG_FILE,updated);config=updated;set_language(language)
                reply(command,message='Настройки интерфейса сохранены.',config=config)
            elif action=='set-autostart':
                enabled=bool(command['values']['enabled']);previous=read_autostart()
                updated=dict(config,autostart=enabled)
                try:
                    set_autostart(enabled);atomic_json(common.CONFIG_FILE,updated)
                except Exception:
                    set_autostart(previous);raise
                config=updated;reply(command,message='Настройка автозапуска сохранена.',config=config)
            elif action in ('test-cf','test-worker'): threading.Thread(target=connectivity.run,args=(command,reply),daemon=True).start()
            elif action=='cancel-test': connectivity.cancel((command.get('values') or {}).get('id',''))
            elif action=='check-version': threading.Thread(target=check_version,args=(command,),daemon=True).start()
            else: raise ValueError('Неизвестная команда: '+action)
        except Exception as exc:
            error=str(exc);logging.exception('Unified command failed')
            if command and command.get('id'): reply(command,False,message=str(exc))
    try: state()
    except OSError as exc: logging.warning('Could not publish proxy status; retrying: %s',exc)
    time.sleep(.2)
(session/'stopped').write_text('1')
