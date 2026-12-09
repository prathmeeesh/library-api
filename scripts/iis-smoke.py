"""Windows x64 IIS Express/ANCM smoke test of the unmodified publish directory.

Creates a private IIS configuration and a uniquely named disposable LocalDB database.
Requires installed x64 IIS Express with ASP.NET Core Module V2, .NET 10 and EF tools.
Does not edit system IIS settings, use a remote host or prove provider/x86 compatibility.
"""
from pathlib import Path
import base64
import json
import os
import secrets
import shutil
import socket
import subprocess
import time
import urllib.error
import urllib.request
import uuid
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
publish = ROOT / "artifacts/publish"
iis = Path(os.environ.get("ProgramW6432", r"C:\Program Files")) / "IIS Express"
module = iis / "Asp.Net Core Module/V2/aspnetcorev2.dll"
if os.name != "nt" or not (iis / "iisexpress.exe").is_file() or not module.is_file():
    raise SystemExit("Requires Windows x64 IIS Express and ASP.NET Core Module V2.")
if not (publish / "web.config").is_file():
    raise SystemExit("Publish and run scripts/check-publish.py first.")
dotnet = ROOT / ".tools/dotnet/dotnet.exe"
if not dotnet.exists():
    dotnet = Path(shutil.which("dotnet") or "dotnet")
database = "LibraryApiIis_" + uuid.uuid4().hex
results = ROOT / "TestResults" / database
results.mkdir(parents=True)
env = os.environ.copy()
env.update({"DOTNET_ROOT": str(dotnet.parent), "PATH": str(dotnet.parent) + os.pathsep + env["PATH"],
    "ASPNETCORE_ENVIRONMENT": "Production", "Demo__ReadOnly": "true", "AllowedHosts": "localhost",
    "ConnectionStrings__Default": r"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true;Database=" + database,
    "Jwt__Key": base64.b64encode(secrets.token_bytes(64)).decode(),
    "Jwt__Issuer": "LibraryApi.IisTests", "Jwt__Audience": "LibraryApi.IisTests.Client",
    "DataProtection__KeyPath": str(results / "keys"), "Maintenance__AllowChanges": "true",
    "IIS_BIN": str(iis), "IIS_USER_HOME": str(results), "DOTNET_EnableDiagnostics": "0"})
# Inherited listener settings must not override the private IIS binding.
for name in ("ASPNETCORE_URLS", "ASPNETCORE_HTTP_PORTS", "ASPNETCORE_HTTPS_PORTS", "ASPNETCORE_HTTPS_PORT"):
    env.pop(name, None)
with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]
tree = ET.parse(iis / "AppServer/applicationhost.config")
config = tree.getroot()
section_group = config.find("./configSections/sectionGroup[@name='system.webServer']")
if section_group.find("section[@name='aspNetCore']") is None:
    ET.SubElement(section_group, "section", {"name": "aspNetCore", "overrideModeDefault": "Allow"})
globals_node = config.find("./system.webServer/globalModules")
ET.SubElement(globals_node, "add", {"name": "AspNetCoreModuleV2", "image": str(module)})
modules = config.find("./location/system.webServer/modules")
ET.SubElement(modules, "add", {"name": "AspNetCoreModuleV2"})
pool = config.find("./system.applicationHost/applicationPools/add[@name='IISExpressAppPool']")
pool.set("managedRuntimeVersion", "")
pool.attrib.pop("CLRConfigFile", None)
site = config.find("./system.applicationHost/sites/site")
site.set("name", database)
site.find("application/virtualDirectory").set("physicalPath", str(publish))
site.find("bindings/binding").set("bindingInformation", ":" + str(port) + ":localhost")
for node in config.findall(".//*[@directory]"):
    node.set("directory", str(results / "logs"))
private_config = results / "applicationhost.config"
tree.write(private_config, encoding="utf-8", xml_declaration=True)
hidden = subprocess.CREATE_NO_WINDOW
process = None
log = None
report = {"host": "Windows x64 IIS Express / ANCM V2", "published_web_config_modified": False,
          "transport": "loopback HTTP only; no login or personal data", "passed": False}

def redact(text):
    return text.replace(env["Jwt__Key"], "[REDACTED]").replace(env["ConnectionStrings__Default"], "[REDACTED]")

def run(command, name):
    result = subprocess.run([str(c) for c in command], cwd=ROOT, env=env, capture_output=True,
        text=True, encoding="utf-8", errors="replace", creationflags=hidden)
    (results / name).write_text(redact(result.stdout + result.stderr), encoding="utf-8")
    if result.returncode:
        raise RuntimeError(name + " failed; inspect the private redacted log.")

def request(path, data=None):
    req = urllib.request.Request(f"http://localhost:{port}" + path, data=data,
        headers={"Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=5) as response:
            return response.status, response.read(), dict(response.headers)
    except urllib.error.HTTPError as error:
        return error.code, error.read(), dict(error.headers)

try:
    run([dotnet, "ef", "database", "update", "--no-build", "--configuration", "Release"], "migration.log")
    run([dotnet, publish / "LibraryApi.dll", "--maintenance=seed"], "seed.log")
    env["Maintenance__AllowChanges"] = "false"
    log = (results / "iis.log").open("w", encoding="utf-8")
    process = subprocess.Popen([str(iis / "iisexpress.exe"), "/config:" + str(private_config),
        "/site:" + database, "/systray:false"], env=env, cwd=publish,
        stdout=log, stderr=subprocess.STDOUT, creationflags=hidden)
    deadline = time.monotonic() + 40
    last_status = None
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError("Owned IIS Express process exited; inspect iis.log.")
        try:
            last_status, body, headers = request("/health")
            if last_status == 200 and json.loads(body)["status"] == "healthy":
                break
        except (OSError, ValueError):
            pass
        time.sleep(.25)
    else:
        raise RuntimeError("IIS startup failed; last HTTP status: " + str(last_status))
    assert request("/ready")[0] == 200
    status, body, headers = request("/api/catalogue")
    assert status == 200 and json.loads(body)["total"] == 14
    for path in ("/", "/catalogue", "/css/site.css", "/js/app.js"):
        assert request(path)[0] == 200, path
    assert request("/api/auth/register", b"{}")[0] == 403
    assert request("/api/admin/summary")[0] == 403
    assert request("/swagger/index.html")[0] == 404
    status, body, headers = request("/api/session")
    session = json.loads(body)
    assert status == 200 and session["readOnlyDemo"] and not session["authenticated"]
    assert session["email"] is None and session["csrfToken"] is None
    report.update(passed=True, catalogue_records=14,
        checks=["health", "ready/schema", "catalogue", "Razor pages", "static assets",
                "registration denied", "private reads denied", "Swagger absent", "anonymous demo session"])
finally:
    if process and process.poll() is None:
        process.terminate()
        try:
            process.wait(timeout=15)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
    if log:
        log.close()
    for file in results.glob("*.log"):
        file.write_text(redact(file.read_text(encoding="utf-8", errors="replace")), encoding="utf-8")
    # The only deletion is the database generated by this invocation; never accept a database argument.
    assert database.startswith("LibraryApiIis_") and len(database) == len("LibraryApiIis_") + 32
    run([dotnet, "ef", "database", "drop", "--force", "--no-build", "--configuration", "Release"], "cleanup.log")
    report["disposable_database_removed"] = True
    (ROOT / "TestResults/iis-smoke.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
print(json.dumps(report, indent=2))
