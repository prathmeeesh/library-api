"""Fail if the publish directory includes source/test/private files or usable JSON secrets."""
from pathlib import Path
import json, sys
import xml.etree.ElementTree as ET
root = Path(__file__).resolve().parents[1] / 'artifacts/publish'
findings = []
if not (root / 'LibraryApi.dll').is_file() or not (root / 'web.config').is_file():
    findings.append('Missing application assembly or IIS configuration')
else:
    try:
        config = ET.parse(root / 'web.config').getroot()
        module = config.find('./location/system.webServer/aspNetCore')
        handler = config.find('./location/system.webServer/handlers/add')
        if module is None or module.get('processPath') != 'dotnet' or module.get('arguments') != r'.\LibraryApi.dll':
            findings.append('IIS must launch the portable assembly through dotnet')
        if module is None or module.get('hostingModel') != 'inprocess' or module.get('stdoutLogEnabled') != 'false':
            findings.append('Unexpected IIS hosting/logging configuration')
        if config.findall('.//environmentVariable'):
            findings.append('Do not embed deployment environment values in web.config')
        if handler is None or handler.get('modules') != 'AspNetCoreModuleV2':
            findings.append('Missing ASP.NET Core Module V2 handler')
    except ET.ParseError:
        findings.append('Invalid web.config XML')
for required in ('wwwroot/css/site.css', 'wwwroot/js/app.js', 'LibraryApi.runtimeconfig.json',
                 'runtimes/win-x86/native/Microsoft.Data.SqlClient.SNI.dll',
                 'runtimes/win-x64/native/Microsoft.Data.SqlClient.SNI.dll'):
    if not (root / required).is_file(): findings.append('Missing runtime/static asset: ' + required)
runtime_file = root / 'LibraryApi.runtimeconfig.json'
if runtime_file.is_file():
    runtime = json.loads(runtime_file.read_text(encoding='utf-8-sig')).get('runtimeOptions', {})
    frameworks = {f['name']: f['version'] for f in runtime.get('frameworks', [])}
    if runtime.get('tfm') != 'net10.0' or not all(frameworks.get(name, '').startswith('10.')
            for name in ('Microsoft.NETCore.App', 'Microsoft.AspNetCore.App')):
        findings.append('Expected framework-dependent .NET 10 and ASP.NET Core 10')
for path in root.rglob('*'):
    if not path.is_file(): continue
    relative = path.relative_to(root)
    if any(part in {'.git', '.tools', 'TestResults', 'e2e', 'tests', 'docs', 'scripts', 'artifacts'} for part in relative.parts):
        findings.append(relative.as_posix())
    if path.suffix.lower() in {'.cs', '.pdb', '.trx', '.pfx', '.pem', '.key', '.mdf', '.ldf', '.pubxml', '.pubxmluser'} or path.name.startswith('.env') or path.name == 'global.json':
        findings.append(relative.as_posix())
    if path.name.startswith('appsettings') and path.suffix == '.json':
        data = json.loads(path.read_text(encoding='utf-8-sig'))
        if data.get('Jwt', {}).get('Key') or any(data.get('ConnectionStrings', {}).values()):
            findings.append(relative.as_posix() + ': secret configuration')
print(json.dumps({'publish_files': sum(p.is_file() for p in root.rglob('*')), 'findings': sorted(set(findings))}, indent=2))
sys.exit(bool(findings))
