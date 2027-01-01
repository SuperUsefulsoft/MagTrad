"""Runs LibreTranslate for this computer only: serve.py 5017
It ends by itself after 15 minutes without use, so that nobody has to stop it."""
import os
import sys
import threading
import time

folder = os.path.dirname(os.path.abspath(__file__))
for name in ("DATA", "CONFIG", "CACHE"):
    os.environ["XDG_%s_HOME" % name] = os.path.join(folder, "data", name.lower())
for name in [n for n in os.environ if n.startswith(("ARGOS_", "LT_"))]:
    del os.environ[name]

log = open(os.path.join(folder, "log.txt"), "w", encoding="utf-8", buffering=1)
sys.stdout = sys.stderr = log
os.chdir(folder)

port = sys.argv[1]
idle = float(sys.argv[2]) if len(sys.argv) > 2 else 900
last = time.monotonic()
busy = 0
lock = threading.Lock()


def version():
    try:
        return os.path.getmtime(os.path.join(folder, "languages.txt"))
    except OSError:
        return None


started = version()


def watch():
    while True:
        time.sleep(1)
        with lock:
            # MagTrad starts it again when it is needed, and then it has the new languages.
            if busy == 0 and version() != started:
                print("Stopped, as the languages changed.")
                os._exit(0)
            if busy == 0 and time.monotonic() - last > idle:
                print("Stopped, as it was not used.")
                os._exit(0)


def counted(app):
    def call(environ, start_response):
        global busy, last
        with lock:
            busy += 1
        try:
            return app(environ, start_response)
        finally:
            with lock:
                busy -= 1
                last = time.monotonic()
    return call


import logging

import libretranslate.init
import libretranslate.language
libretranslate.init.boot = lambda *a, **k: None  # it would download all languages when there are few

# It would end each translation with the mark of the original, or without any: "What is it?" became "What is it".
improve = libretranslate.language.improve_translation_formatting
libretranslate.language.improve_translation_formatting = lambda source, translation, *more: improve(source, translation, False)

from libretranslate.app import create_app
from libretranslate.main import get_args
from waitress import serve

sys.argv = ["libretranslate", "--host", "127.0.0.1", "--port", port, "--disable-web-ui", "--disable-files-translation"]
args = get_args()
app = create_app(args)
logging.disable(logging.WARNING)  # otherwise every text that is translated goes into the log
threading.Thread(target=watch, daemon=True).start()
print("Ready")
serve(counted(app), host="127.0.0.1", port=int(port), threads=4)
