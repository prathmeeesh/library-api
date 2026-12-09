"""Conservative candidate-tree checks; never prints matching secret values.
This does not inspect external secret stores or prove Git history was cleaned.
"""
from pathlib import Path
import hashlib, json, re, subprocess, sys
root = Path(__file__).resolve().parents[1]
result = subprocess.run(["git", "-c", "safe.directory=" + root.as_posix(), "ls-files", "--cached", "--others", "--exclude-standard"],
                        cwd=root, capture_output=True, text=True, check=True)
paths = sorted(set(result.stdout.splitlines()))
blocked = "3CE1F844400834DE1873EAF3EE66ECD992999F6D04541AE538603DEA8B7AFB8F"
findings = []
token_patterns = [
    r"-----BEGIN (?:RSA |EC |OPENSSH |DSA )?PRIVATE KEY-----",
    r"\bgh[pousr]_[A-Za-z0-9]{30,}",
    r"\bgithub_pat_[A-Za-z0-9_]{40,}",
    r"\bsk-(?:proj-)?[A-Za-z0-9_-]{40,}",
    r"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b"
]
for name in paths:
    path = root / name
    if not path.is_file(): continue
    if any(p.lower() in {"bin", "obj", "testresults", "node_modules", ".tools"} for p in path.relative_to(root).parts):
        findings.append({"path": name, "rule": "generated-output"})
    if path.name == ".env" or path.suffix.lower() in {".pfx", ".p12", ".pem", ".key", ".mdf", ".ldf"}:
        findings.append({"path": name, "rule": "private-file"})
    if path.suffix.lower() in {".png", ".jpg", ".webm"}: continue
    try: text = path.read_text(encoding="utf-8-sig")
    except UnicodeError: continue
    if any(re.search(pattern, text) for pattern in token_patterns):
        findings.append({"path": name, "rule": "credential-format"})
    for candidate in re.findall(r"""["']([^"'\r\n]{16,})["']""", text):
        if hashlib.sha256(candidate.encode()).hexdigest().upper() == blocked:
            findings.append({"path": name, "rule": "historical-key"})
    if path.name.startswith("appsettings") and path.suffix == ".json":
        data = json.loads(text)
        if data.get("Jwt", {}).get("Key") or any(data.get("ConnectionStrings", {}).values()):
            findings.append({"path": name, "rule": "tracked-secret-configuration"})
print(json.dumps({"candidate_files":len(paths), "findings":findings, "scope":"candidate tree only; history exposure remains a separate gate"},indent=2))
sys.exit(1 if findings else 0)
