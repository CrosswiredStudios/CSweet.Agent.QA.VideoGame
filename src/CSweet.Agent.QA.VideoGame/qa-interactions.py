import hashlib
import json
import pathlib
import subprocess
import sys
import zipfile

sys.path.insert(0, '/opt/browser')
from extract import extract

# Evidence has no size cap: Core stages exported archives in parts (C-Sweet ComputeEvidenceParts). Everything the
# run recorded is kept, in a stable order: result, authored test, screenshot, trace, then anything else.
ORDER = ['result.json', 'test.cjs', 'final.png', 'trace.zip']


def build_content_digest(directory):
    # Match the SDK recorder: depth-first UTF-16 ordinal paths, NUL, file digest.
    entries = []

    def visit(folder):
        for entry in sorted(folder.iterdir(), key=lambda path: path.name.encode('utf-16-be')):
            if entry.is_dir():
                visit(entry)
            elif entry.is_file():
                with entry.open('rb') as content:
                    entries.append(entry.relative_to(directory).as_posix() + '\0' +
                                   hashlib.file_digest(content, 'sha256').hexdigest())

    visit(directory)
    return hashlib.sha256('\n'.join(entries).encode('utf-8')).hexdigest()


request = json.loads(sys.argv[1])
root = pathlib.Path('/tmp/build')
root.mkdir()
extract('/input/build.zip', root, request['buildSha256'])
subprocess.run(['node', '/checks/runner.cjs', json.dumps(request)], timeout=22, check=True)
evidence = pathlib.Path('/evidence')
scenarios = evidence / 'scenarios.json'
if scenarios.exists():
    evaluation = json.loads(scenarios.read_text())
    if isinstance(evaluation, dict):
        # The archive was verified before extraction. Bind to its files here, outside
        # the browser script. The transport ZIP hash is a different digest.
        evaluation['build'] = build_content_digest(root)
        scenarios.write_text(json.dumps(evaluation, separators=(',', ':')))
report = json.loads((evidence / 'result.json').read_text())
known = [name for name in ORDER if (evidence / name).exists()]
names = known + sorted(f.name for f in evidence.iterdir() if f.name not in known and f.name != 'evidence.zip')
report.setdefault('omittedEvidence', [])
(evidence / 'result.json').write_text(json.dumps(report))
with zipfile.ZipFile(evidence / 'evidence.zip', 'w', zipfile.ZIP_DEFLATED) as archive:
    for name in names:
        archive.write(evidence / name, name)
digest = hashlib.sha256()
with open(evidence / 'evidence.zip', 'rb') as packed:
    for block in iter(lambda: packed.read(1024 * 1024), b''):
        digest.update(block)
report['evidenceSha256'] = digest.hexdigest()
report['evidenceBytes'] = (evidence / 'evidence.zip').stat().st_size
# The approved callback allows 8 KiB stdout. Full assertion evidence is in the
# digest-identified ZIP, not squeezed or truncated into the control receipt.
receipt = {key: report[key] for key in ('requestId', 'sourceCommitSha', 'buildSha256',
           'scriptSha256', 'browserVersion', 'passed', 'evidenceSha256', 'evidenceBytes')}
receipt['checkCount'] = len(report['checks'])
receipt['errorCount'] = len(report['errors'])
receipt['omittedEvidence'] = report['omittedEvidence']
print(json.dumps(receipt, separators=(',', ':')))
