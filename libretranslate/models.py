"""Downloads the language files that LibreTranslate needs: models.py ja,zh en
From each of the first languages to English, and from English to the last one. Other pairs go by way of English."""
import os
import sys

folder = os.path.dirname(os.path.abspath(__file__))
for name in ("DATA", "CONFIG", "CACHE"):
    os.environ["XDG_%s_HOME" % name] = os.path.join(folder, "data", name.lower())
for name in [n for n in os.environ if n.startswith("ARGOS_")]:
    del os.environ[name]

from argostranslate import package
from argostranslate.sbd import MiniSBDSentencizer
from minisbd import models as sentences


def installed():
    return {(p.from_code, p.to_code) for p in package.get_installed_packages() if p.from_code}


def main():
    sources, target = [c for c in sys.argv[1].split(",") if c], sys.argv[2]
    wanted = [(c, "en") for c in sources if c != "en"] + ([("en", target)] if target != "en" else [])
    missing = [pair for pair in wanted if pair not in installed()]
    if missing:
        package.update_package_index()
        offered = {(p.from_code, p.to_code): p for p in package.get_available_packages()}
        for pair in missing:
            if pair not in offered:
                continue
            print("%s to %s" % (offered[pair].from_name, offered[pair].to_name))
            offered[pair].install()
            if pair not in installed():
                raise SystemExit("The files for %s to %s could not be downloaded." % pair)
    # Small files that divide text into sentences. Without them, LibreTranslate would download them in the middle of a translation.
    have = installed()
    names = MiniSBDSentencizer.LANGUAGE_CODE_MAPPING
    sentences.download_models(sorted({"en"} | {names.get(c, c) for pair in have for c in pair}), print)
    # MagTrad reads from this which languages are there. It is written last, when everything is complete.
    with open(os.path.join(folder, "languages.txt"), "w", encoding="ascii") as file:
        file.write("\n".join("%s %s" % pair for pair in sorted(have)))
    lacking = [pair for pair in wanted if pair not in have]
    if lacking:
        raise SystemExit("LibreTranslate offers no files for: " + ", ".join("%s to %s" % pair for pair in lacking))


main()
