"""Fail when NuGet's JSON report contains a vulnerability or an audit error."""
import json,sys
data=json.load(open(sys.argv[1],encoding="utf-8-sig"))
findings=[]
def visit(value):
    if isinstance(value,dict):
        if value.get("vulnerabilities"):findings.append({"package":value.get("id"),"advisories":value["vulnerabilities"]})
        if value.get("problem"):findings.append({"audit_problem":value["problem"]})
        for child in value.values():visit(child)
    elif isinstance(value,list):
        for child in value:visit(child)
visit(data)
print(json.dumps({"findings":findings},indent=2))
sys.exit(bool(findings))
