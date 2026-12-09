"""Run browser verification against an owned disposable SQL Server database.
Requires Python 3, .NET 10, restored local EF tool and e2e npm dependencies.
Never target an existing application database. No production deployment is performed.
"""
from pathlib import Path
import argparse, base64, json, os, secrets, shutil, ssl, subprocess, sys, time, urllib.request, uuid
# Playwright's report contains non-ASCII marks; a Windows pipe would otherwise use cp1252 and fail after a successful run.
sys.stdout.reconfigure(encoding="utf-8", errors="replace")

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument("--port", type=int, default=7443)
parser.add_argument("--published", action="store_true", help="Run the actual artifacts/publish output instead of the build directory")
parser.add_argument("--update-media", action="store_true", help="Explicitly refresh reviewable docs media; default output remains ignored")
args = parser.parse_args()
application_root = ROOT / "artifacts/publish" if args.published else ROOT
assembly = application_root / "LibraryApi.dll" if args.published else ROOT / "bin/Release/net10.0/LibraryApi.dll"
if not assembly.is_file():
    raise SystemExit("Build/publish the application before verification.")
if not 1024 <= args.port <= 65535:
    raise SystemExit("Choose an unprivileged local port.")
dotnet = ROOT / ".tools/dotnet/dotnet.exe"
if not dotnet.exists():
    dotnet = Path(shutil.which("dotnet") or "dotnet")
env = os.environ.copy()
env["LIBRARYAPI_CAPTURE_MEDIA"] = "1" if args.update_media else "0"
env["DOTNET_ROOT"] = str(dotnet.parent)
env["PATH"] = str(dotnet.parent) + os.pathsep + env["PATH"]
env["DOTNET_EnableDiagnostics"] = "0"
env["ASPNETCORE_ENVIRONMENT"] = "Development"
database = "LibraryApiBrowser_" + uuid.uuid4().hex
server = env.get("LIBRARYAPI_TEST_SQLSERVER", r"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true")
env["ConnectionStrings__Default"] = server.rstrip(";") + ";Database=" + database
env["Jwt__Key"] = base64.b64encode(secrets.token_bytes(64)).decode()
env["Jwt__Issuer"] = "LibraryApi.BrowserTests"
env["Jwt__Audience"] = "LibraryApi.BrowserTests.Client"
env["Maintenance__AllowChanges"] = "true"
env["Maintenance__AdminEmail"] = "admin@example.org"
env["LIBRARYAPI_ADMIN_EMAIL"] = env["Maintenance__AdminEmail"]
env["LIBRARYAPI_ADMIN_PASSWORD"] = base64.b64encode(secrets.token_bytes(24)).decode()
env["LIBRARYAPI_BASE_URL"] = "https://localhost:" + str(args.port)
env["ASPNETCORE_URLS"] = env["LIBRARYAPI_BASE_URL"]
results = ROOT / "TestResults"
results.mkdir(exist_ok=True)
env["DataProtection__KeyPath"] = str(results / ("keys-" + database))
process = None
server_log = None
hidden = subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0
ssl_context = ssl._create_unverified_context()  # Only this loopback development certificate.
def safe(text):
    for value in (env["Jwt__Key"], env["LIBRARYAPI_ADMIN_PASSWORD"], env["ConnectionStrings__Default"], server):
        text = text.replace(value, "[REDACTED]")
    return text
def run(command, name, cwd=ROOT):
    result = subprocess.run([str(c) for c in command], cwd=cwd, env=env, text=True, encoding="utf-8",
                            errors="replace", stdout=subprocess.PIPE, stderr=subprocess.STDOUT, creationflags=hidden)
    (results / name).write_text(safe(result.stdout), encoding="utf-8")
    if result.returncode:
        raise RuntimeError(name + " failed. " + safe(result.stdout[-7000:]))
    return result.stdout
def request(path, body=None, token=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    req = urllib.request.Request(env["LIBRARYAPI_BASE_URL"] + path,
         data=json.dumps(body).encode() if body is not None else None, headers=headers)
    with urllib.request.urlopen(req, context=ssl_context, timeout=5) as response:
        data = response.read().decode()
        try: return json.loads(data)
        except json.JSONDecodeError: return data
def start():
    global process, server_log
    server_log = (results / "browser-server.log").open("a", encoding="utf-8")
    process = subprocess.Popen([str(dotnet), str(assembly)],
        cwd=application_root, env=env, stdout=server_log, stderr=subprocess.STDOUT, creationflags=hidden)
    until = time.monotonic() + 45
    while time.monotonic() < until:
        if process.poll() is not None: raise RuntimeError("Local application exited; inspect redacted server log.")
        try:
            if request("/health")["status"] == "healthy": return
        except Exception: pass
        time.sleep(.3)
    raise RuntimeError("Local application did not become healthy within 45 seconds.")
def stop():
    global process, server_log
    if process and process.poll() is None:
        process.terminate()
        try: process.wait(timeout=15)
        except subprocess.TimeoutExpired: process.kill(); process.wait()
    if server_log: server_log.close()
    process = None
try:
    run([dotnet, "ef", "database", "update", "--no-build", "--configuration", "Release"], "browser-migration.log")
    run([dotnet, assembly, "--maintenance=seed"], "browser-seed.log")
    start()
    request("/api/auth/register", {"email": env["LIBRARYAPI_ADMIN_EMAIL"], "password": env["LIBRARYAPI_ADMIN_PASSWORD"]})
    run([dotnet, assembly, "--maintenance=promote-admin"], "browser-admin.log")
    npm = shutil.which("npm.cmd" if os.name == "nt" else "npm")
    output = run([npm, "test"], "browser-tests.log", ROOT / "e2e")
    before = request("/api/catalogue")["total"]
    stop()
    start()
    after = request("/api/catalogue")["total"]
    token = request("/api/auth/login", {"email": env["LIBRARYAPI_ADMIN_EMAIL"], "password": env["LIBRARYAPI_ADMIN_PASSWORD"]})
    summary = request("/api/admin/summary", token=token)
    assert before == after and before >= 14
    assert summary["archived"] >= 1
    fullstack_results = json.loads((ROOT / "e2e/test-results/results.json").read_text(encoding="utf-8"))["stats"]
    stop()
    env["Demo__ReadOnly"] = "true"
    env["LIBRARYAPI_READ_ONLY_TEST"] = "1"
    start()
    read_only_output = run([npm, "test"], "browser-readonly-tests.log", ROOT / "e2e")
    readonly_results = json.loads((ROOT / "e2e/test-results/results.json").read_text(encoding="utf-8"))["stats"]
    report = {"local_url": env["LIBRARYAPI_BASE_URL"], "public_deployment": False,
              "catalogue_before_restart": before, "catalogue_after_restart": after,
              "admin_authentication_after_restart": True, "archived_book_persisted": True,
              "test_database": "owned disposable SQL Server", "development_tls_validation_bypassed": True,
              "fullstack_browser_results": fullstack_results, "read_only_browser_results": readonly_results,
              "published_artifact": args.published}
    (results / "browser-verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(safe(output[-6000:]))
    print(safe(read_only_output[-2000:]))
    print("Database persistence and administrator authentication verified after process restart.")
finally:
    stop()
    found = False
    if (results / "browser-server.log").exists():
        text = (results / "browser-server.log").read_text(encoding="utf-8", errors="replace")
        found = any(value in text for value in (env["Jwt__Key"], env["LIBRARYAPI_ADMIN_PASSWORD"]))
        (results / "browser-server.log").write_text(safe(text), encoding="utf-8")
        (results / "browser-log-secret-scan.json").write_text(json.dumps({"credential_matches": int(found)}) + "\n")
        if found: print("FAILURE: a synthetic credential appeared in local server output; redacted for investigation.")
    assert database.startswith("LibraryApiBrowser_") and len(database) == len("LibraryApiBrowser_") + 32
    run([dotnet, "ef", "database", "drop", "--force", "--no-build", "--configuration", "Release"], "browser-database-cleanup.log")
    if found:
        raise RuntimeError("Synthetic credential logging detected; verification failed after safe cleanup.")
