"""Writes assets/voices.txt: every file the announcing voices need, where to get it and its SHA-256.

Isola downloads them itself, only once announcing is turned on, from the projects' own places at a fixed version:
Hugging Face for the voices, PyPI for the programs. The PyPI packages are zip files holding far more than the few
files wanted, so each of those is fetched on its own by its place in the package (a range request), and checked
against its own SHA-256 like the rest.

    python tools/voices/make.py <empty folder to download into>
"""
import hashlib, json, os, sys, urllib.request, zipfile, struct

VOICES = "https://huggingface.co/KittenML/kitten-tts-2-nano/resolve/0843ae614780b04e4260c91b601e374c4b81250d/"
PACKAGES = {"onnxruntime": ("1.32.0", "cp312-cp312-win_amd64"), "espeakng_loader": ("0.2.4", "py3-none-win_amd64"),
            "misaki": ("0.9.4", "py3-none-any"), "msvc-runtime": ("14.51.36231", "cp313-cp313-win_amd64")}
LANGUAGES = {"en": "gmw/en-US", "de": "gmw/de", "es": "roa/es", "it": "roa/it", "pt": "roa/pt-BR", "ru": "zle/ru", "hi": "inc/hi", "fr": "roa/fr"}
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "assets", "voices.txt")

folder = sys.argv[1]
os.makedirs(folder, exist_ok=True)

def get(url, name):
    path = os.path.join(folder, name)
    if not os.path.exists(path):
        with urllib.request.urlopen(url) as r, open(path + ".part", "wb") as f:
            while b := r.read(1 << 20): f.write(b)
        os.replace(path + ".part", path)
    return path

rows = []
def row(group, to, url, offset, packed, size, sha): rows.append("\t".join(map(str, (group, to, url, offset, packed, size, sha))))

def whole(group, to, url):
    data = open(get(url, os.path.basename(url)), "rb").read()
    row(group, to, url, 0, len(data), len(data), hashlib.sha256(data).hexdigest())

def member(group, to, url, archive, name):
    """One file out of a zip, by where its bytes are."""
    with zipfile.ZipFile(archive) as z, open(archive, "rb") as f:
        i = z.getinfo(name)
        f.seek(i.header_offset); h = f.read(30)
        offset = i.header_offset + 30 + sum(struct.unpack("<HH", h[26:30]))
        row(group, to, url, offset, i.compress_size, i.file_size, hashlib.sha256(z.read(name)).hexdigest())

def package(name):
    version, tag = PACKAGES[name]
    files = json.load(urllib.request.urlopen(f"https://pypi.org/pypi/{name}/{version}/json"))["urls"]
    f = next(x for x in files if x["filename"].endswith(tag + ".whl"))
    path = get(f["url"], f["filename"])
    assert hashlib.sha256(open(path, "rb").read()).hexdigest() == f["digests"]["sha256"], name
    return f["url"], path

url, z = package("onnxruntime")
member("base", "run/onnxruntime.dll", url, z, "onnxruntime/capi/onnxruntime.dll")
url, z = package("msvc-runtime")
for dll in ("vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "msvcp140_1.dll"):
    member("base", "run/" + dll, url, z, next(n for n in zipfile.ZipFile(z).namelist() if n.endswith("/Scripts/" + dll)))
url, z = package("espeakng_loader")
data = "espeakng_loader/espeak-ng-data/"
member("base", "run/espeak-ng.dll", url, z, "espeakng_loader/espeak-ng.dll")
# English comes with every language: each one says the odd English word in the middle of a sentence
for f in ("phontab", "phonindex", "phondata", "intonations", "en_dict", "lang/gmw/en", "lang/gmw/en-US"): member("base", "run/espeak-ng-data/" + f, url, z, data + f)
whole("base", "vocab.json", VOICES + "vocab.json")
for lang, file in LANGUAGES.items():
    whole(lang, f"kitten_tts_2_nano_{lang}.onnx", VOICES + f"kitten_tts_2_nano_{lang}.onnx")
    if lang != "en":
        for f in (f"{lang}_dict", "lang/" + file): member(lang, "run/espeak-ng-data/" + f, url, z, data + f)
murl, mz = package("misaki")
for f in ("us_gold.json", "us_silver.json"): member("en", f, murl, mz, "misaki/data/" + f)
whole("en", "cmu_misaki_us.json", VOICES + "g2p/cmu_misaki_us.json")
for lang in LANGUAGES:
    u = VOICES + f"voices_{lang}.npz"; p = get(u, f"voices_{lang}.npz")
    for n in zipfile.ZipFile(p).namelist(): member(f"{lang}/{n[:-4]}", n, u, p, n)

with open(OUT, "w", encoding="utf-8", newline="\n") as f: f.write("\n".join(rows) + "\n")
sizes = {}
for r in rows:
    g, _, _, _, packed, *_ = r.split("\t"); sizes[g] = sizes.get(g, 0) + int(packed)
print(len(rows), "files;", {g: round(n / 1e6, 1) for g, n in sizes.items() if "/" not in g}, "MB; a voice", round(sizes["en/serena"] / 1e6, 1))
