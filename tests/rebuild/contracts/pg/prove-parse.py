#!/usr/bin/env python3
"""Parse contract JSON. pg/ may contain select-1.json only. No network."""
from __future__ import annotations

import hashlib
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[4]
SERVICE_DIRS = [
    ROOT / "tests/rebuild/contracts/rpc-portal-go",
    ROOT / "tests/rebuild/contracts/edge-go",
    ROOT / "tests/rebuild/contracts/dev-portal-go",
    ROOT / "tests/rebuild/contracts/fcgbds-dashboard-go",
]
PG_DIR = ROOT / "tests/rebuild/contracts/pg"
PG_JSON = PG_DIR / "select-1.json"
# sha256 of private schema identifiers. Plain names are not stored.
PRIVATE = {
    "006b8081f341cff5b541fe48a3335e3b69fc647be6213907b25ddf4a87843d58",
    "0214fbba5dca33952b7ba5befa34d8e38b241a52099a63cf5f77e1871db989f2",
    "02fa7f1d60a6bbe7f7e522a06c84f4469435f4ca910aedfc5e671d29025753e7",
    "03182fceea48b822ccf8cef3daf185823e6740e72a0eb013119f0a4273262141",
    "03621f8d05c3fecdcd62a601c06dc2da0df4e41f7b812f773a2dd1e8c3e11411",
    "08be650a59f1481d12b818b5256da7fd9f92bf42bac4e8619458216c580ffad7",
    "0e472d5524290a3279ab6d52e66015bcc8508126a6dc643c1fefe68375e5e018",
    "0ffdb256d2f1d3018c81c124aab4a61ea5655346408ed392b659566c8364dfaa",
    "129f6fc7aa6fa4442715c10d1df0ce77280a0dd5e808f09aaf17cd06b9bc950c",
    "153cdaaec56103da0c71f1ff5a0786849d190d369ece1e63940081d8b3ecbd8d",
    "175c76f3deb5339de8a31ea24b56e5d27042c50eb4c313e5acd23d25999c35d5",
    "1a37564cc982a4653a3c19f085bcfe4779cc7a0ed48fe10fb62bd3b29ad5d10b",
    "1a72fad952bfc71675499d8db0dec752279b31b4eec5f92ae160b263c909796b",
    "1a9f478ced0cb62f39b79d9ba8d8456ca24f8a46778a4a4e98e7085bdc25520f",
    "1b2d7fac6101c6520392b6b455ca3951601e5fa82a4a19073e8a770335768fce",
    "1c32db4bd3853dc5c13ce138823a2694c3011750c52883c2b29847b310cc2e4e",
    "1e617a04e535231b32a25dc9893372072ed57b45bfaae026ed40c498c0ef09bd",
    "213ad9f436d33782ac57e1c53eed1f156286e1bb3b646b3e4c3a10512fbab289",
    "2913a3d797b99b9e3ba01251abf926295ab32962dc8945c7f7694b0a424f16c3",
    "293523c3bf5bf430b2fff06cd20f620382fdba701eb6d779afe36acfa27542b7",
    "2b1f8b79d23f006b90fb9779b47312a6a2d1df45c92474a831d3a789bba303d4",
    "2d6ee9a1ca42adcbf9ba0a6a2e142d81da07f1f78753535d710684d11222e84d",
    "301aff921c89149fa61d6842cd6693f34b42001133453dad25c7c61a58182289",
    "35c8f08ac78683dcc8bf7965f94436b6a9dbb00ed33ef5a59bee14391906defc",
    "3a8537ece1e8f3f461276d135ec2b8c7e96e8aa480fee98e2e22572f5e85ee65",
    "3ec4c53e7eed288d0e837c312225c0447afcb07dafd00b99ae7cbb7b787a8b29",
    "41959e5b182f400b0228b978c91408aaa19bb2a7805e0cfa3f789641eed45309",
    "447ae98d80a854e02c5059cba1e79a3a3c68befab42c0902a1030f96bae5d3d8",
    "4999c6c6c7badf456f5b0053b09a2076bdb2391a09ab10c9064a680f8f9a0b30",
    "4f67eb60cd4e8e2c06dfa503b09b6780c94b5354d159fb3b4c7387861926e636",
    "5ddcd03de7f175889e57c869f788bb51fb38fd15d9882dd044f14d1270690440",
    "5f89c8da5be90ea4fb6a9dc197ed98a823d696cc352ec40fb8485c4b4c94e35e",
    "64f7a0631e8fd300a62b4ba1c3fe28b18653ff439d3db42db7975533101d44de",
    "6959b4159575d8dd76d9f3bbe2c6437904f861e7860c35abd18deffb1c3425a0",
    "721e7fd4474e6e23e567e0f3f840f3feaeb87d2be97da86e855b3af127223f85",
    "73506815ba2c598fc625214eae08955d9f486f05a3b86b846b4a988b0b223c1a",
    "737250f70bb33b35b515147673bd1e3ff398a9e5a6deaa48b90b4ae53813a3cd",
    "77034841a902ca2e0e3454c4606c0257ae59e137552172177fde16620f3532ad",
    "823ae5829256b14a6abf2bebb01e5f7ad5afcc43077373e8dabb493a8798baf8",
    "846ac03410aea376f8ac0de70d6cfa86832cdf7e21ab99a0fc0fb8fbcf978d41",
    "84ef690cee5f88c9218fb56d9dd3d0b89110394a98c92139080b17b228fd833a",
    "86a13d9e7f4191e91f61a7dee0b678fb71e8c46180b4a951c3c4787ff8a8dd1f",
    "87d07a8b3526024bc99da2b7d2cd23a584f71f287f6c991872967a5027b3fec9",
    "901a84bb5ac164fa526b91801d6bd7ec9566f25b2bae2169f30068f13c3abce3",
    "96fddd0701d860b80404aabcaccac0d73c811905502f826868e5a17ddfb37b22",
    "a7d3a3f9035b3f2a125b6a16f4fc2a0ffb8ba5b20cd24b785285c3ad5ff571a8",
    "a8d2ac5486d2e464b0139dee8bf97e9173e08dfcc9dfeee54106e5632e08c8d7",
    "b1d40e84139c8fd05845f7adad1bcb25dfdd769c3eb9f1e750aaa0f5896fb57e",
    "b39ad38d787f07c48a950eb7d4f7951b04cbc6a668fa81d331de0247ea3bb349",
    "fd05e8354bf2330dc5310a558379457e1c56a2311784d6c83e83931100fd2bf1",
    "b8b66bda14acb501e5e7a199b3e7ed7c27a0f67375d3d3740612c2173d96847d",
    "b97b251041d34319975c508bcf9ea15820ef5fd45564e325b96ac82937bdab8e",
    "ba5859b742a21a55bd24b6292123e1fe1ad6358a2e4f7716fcc6b2d64ea771c4",
    "bbb29424688c4892bfaffd640ed15e0b1d0495aba59cd09f723e92fee801573f",
    "c1ea3fbddb52f9a40da18f64ac4970312025d72351ba69ff3279957c6f749cdd",
    "c58e1483ae7abb9664bcc38cfe62adb42e3b0a3f6e2a9a7db7a660c73033a096",
    "c68c7e46341651119f37d5b46fdade15309dfa93aaf980839e3f84e8bf66fd77",
    "cd5588db6fc6fb44dd76b006202f9efa2ba5d715272a1ae06fb3c805e6a25289",
    "d27031ebfe4e0f9453d37bba91357bb569af785961d296801fe66e77fb5553c7",
    "d783d37ec5051958b27510c90e4b9d46e6645e3d4ff85a4688fce4030b6e575e",
    "dbeff524d2c1257c114bb836a346234927aeef9ff2d0f6c9d6ccdd5a2287d979",
    "df94059137b6111dbcd1cc458785089a445a8368f29b54e94fe906c8c06205fe",
    "e2f22653f4330d462a08e61a0c8b0a582c44898bd868af88f07da25e1c67346a",
    "e6f25055a6c7c2ec1544d0a8749709be757984683ff4806e6d097ef7f2e46632",
    "e790a38624455aed43d0663d398b727be92b8e301f13ac63ce68aa6b5ab299c7",
    "e85ec0b9f9d4e1b81c1438880c6aa3d6a24c7d811fd7d05d9d43076888c10c78",
    "e9368783a0ad9358ec55bd2b2c6e434f871a2bbf48c096d4dfeedd992a0c7560",
    "e940a049301c58167227d56a416f95482844208961fadbb983eb480f671eeea5",
    "f003ecaed1aebbca1d527b35071a4806047e2feb0c50394cbd3e8ed68350d47d",
    "f12526db5ac17f0b73222d20c06d89ceffd1c310546db2800b7cff0b8b9aed08",
    "f12f66dacda9432c11b1c6103b8651af77b29ef5f281996393aab79d120415ff",
    "fbb3ba52aaacf087f46725a5e54bb570b714d046742376bfe7617b487def8ea2",
    "fc949df5670da01fc6874c2f524d4e221a43da1e2da178b69265fd5d719ca5e5",
}
TOKEN = re.compile(r"[A-Za-z][A-Za-z0-9_]*")
SECRET = re.compile(
    r"(sk_live|rk_live|whsec_|AKIA[0-9A-Z]{16}|-----BEGIN )",
    re.I,
)


def password_key(node):
    if isinstance(node, dict):
        for key, value in node.items():
            if key == "password":
                return True
            if password_key(value):
                return True
    elif isinstance(node, list):
        for item in node:
            if password_key(item):
                return True
    return False


def private_token(text):
    for token in TOKEN.findall(text):
        digest = hashlib.sha256(token.encode()).hexdigest()
        if digest in PRIVATE:
            return True
    return False


pg_json = sorted(p.name for p in PG_DIR.glob("*.json"))
if pg_json != ["select-1.json"]:
    raise SystemExit("pg json must be select-1.json only, got %s" % pg_json)
if not PG_JSON.is_file():
    raise SystemExit("missing %s" % PG_JSON)

files = [PG_JSON]
for directory in SERVICE_DIRS:
    files.extend(sorted(directory.glob("*.json")))

counts = {"pg": 0}
parse_only = []
for path in files:
    text = path.read_text()
    if SECRET.search(text) or private_token(text):
        raise SystemExit("private or secret-shaped bytes in %s" % path.relative_to(ROOT))
    if "PAYMENTS_ENABLED" in text and re.search(
        r'"PAYMENTS_ENABLED"\s*:\s*"(1|true|yes)"', text, re.I
    ):
        raise SystemExit("PAYMENTS_ENABLED on in %s" % path)
    doc = json.loads(text)
    if password_key(doc):
        raise SystemExit("password key in %s" % path.relative_to(ROOT))
    if "cases" not in doc or not isinstance(doc["cases"], list) or not doc["cases"]:
        raise SystemExit("no cases in %s" % path)
    if doc.get("parse_only"):
        parse_only.append(str(path.relative_to(ROOT)))
    counts[path.parent.name] = counts.get(path.parent.name, 0) + 1
    print("parsed", path.relative_to(ROOT), "cases", len(doc["cases"]))

print("counts", json.dumps(counts, sort_keys=True))
print("parse_only", len(parse_only))
print("prove-parse ok")
sys.exit(0)
