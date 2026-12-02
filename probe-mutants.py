import subprocess, sys, re, json, shutil
MUTANTS = json.load(open('probe-mutants.json'))
def run(flt):
    p = subprocess.run(['dotnet','test','tests/Tests/Tests.csproj','-c','Release','--filter',flt,
                        '--logger','console;verbosity=normal','--','xUnit.MaxParallelThreads=1'],
                       capture_output=True, text=True)
    out = p.stdout + p.stderr
    failed = sorted(set(re.findall(r'^\s+Failed (\S+)', out, re.M)))
    passed = sorted(set(re.findall(r'^\s+Passed (\S+)', out, re.M)))
    build = 'error CS' in out or 'Build FAILED' in out
    return p.returncode, failed, passed, build, out
for m in MUTANTS:
    name, file_, old, new, flt = m['name'], m['file'], m['old'], m['new'], m['filter']
    if file_:
        text = open(file_).read()
        if old not in text:
            print(f'QA-RESULT {name} NOT-APPLIED'); sys.stdout.flush(); continue
        open(file_, 'w').write(text.replace(old, new, 1))
    code, failed, passed, build, out = run(flt)
    if file_: open(file_, 'w').write(text)
    short = lambda xs: [x.split('Orphans.')[-1] for x in xs]
    print(f'QA-RESULT {name} exit={code} build_error={build} failed={short(failed)} passed={len(passed)}')
    sys.stdout.flush()
    if build: print(out[-3000:])
