import subprocess, sys, re, json
MUTANTS = json.load(open('probe-mutants.json'))
def run(filter_):
    p = subprocess.run(['dotnet','test','tests/Tests/Tests.csproj','-c','Release','--filter',filter_,
                        '--logger','console;verbosity=normal','--','xUnit.MaxParallelThreads=1'],
                       capture_output=True, text=True)
    out = p.stdout + p.stderr
    failed = sorted(set(re.findall(r'^\s+Failed (\S+)', out, re.M)))
    passed = sorted(set(re.findall(r'^\s+Passed (\S+)', out, re.M)))
    build = 'error CS' in out or 'Build FAILED' in out
    return p.returncode, failed, passed, build, out
rc = 0
for m in MUTANTS:
    name, file_, old, new, flt = m['name'], m['file'], m['old'], m['new'], m['filter']
    if file_:
        text = open(file_).read()
        if old not in text:
            print(f'PROBE-RESULT {name} NOT-APPLIED (pattern missing)'); rc = 1; continue
        open(file_, 'w').write(text.replace(old, new, 1))
    code, failed, passed, build, out = run(flt)
    if file_: open(file_, 'w').write(text)
    short = lambda xs: [x.rsplit('.',2)[-2] + '.' + x.rsplit('.',1)[-1] for x in xs]
    print(f'PROBE-RESULT {name} exit={code} build_error={build} failed={short(failed)} passed={len(passed)}')
    sys.stdout.flush()
    if build: print(out[-3000:])
sys.exit(0)
