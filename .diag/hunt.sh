#!/usr/bin/env bash
# Diagnostic loop: run a test project, find the test that hung (blame sequence file), skip it, run again.
mkdir -p TestResults
hunt() {
  proj=$1; tag=$2
  filter="FullyQualifiedName!~DoesNotExistXyz"
  for i in $(seq 1 30); do
    dir=TestResults/$tag$i
    dotnet test "$proj" -c Release --no-build --filter "$filter" \
      --logger "trx;LogFileName=$tag$i.trx" --results-directory "$dir" \
      --blame-hang-timeout 40s --blame-hang-dump-type none -- xUnit.MaxParallelThreads=1 > "TestResults/$tag$i.log" 2>&1
    echo "$tag iteration $i exit $?"
    hung=$(python3 - "$dir" <<'PY'
import sys,glob,xml.etree.ElementTree as ET
for f in glob.glob(sys.argv[1]+'/**/Sequence_*.xml',recursive=True):
    for e in ET.parse(f).getroot().iter('Test'):
        if e.get('Completed')=='False': print(e.get('Name').split('(')[0])
PY
)
    if [ -z "$hung" ]; then echo "$tag: no hang in iteration $i"; break; fi
    for h in $(echo "$hung" | sort -u); do echo "HUNG($tag): $h"; filter="$filter&FullyQualifiedName!~$h"; done
  done
}
hunt tests/Integration/Neemle.OrmLite.Tests.Integration/Neemle.OrmLite.Tests.Integration.csproj it
python3 - <<'PY'
import glob,xml.etree.ElementTree as ET
ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
for f in sorted(glob.glob('TestResults/it*/*.trx')):
    for r in ET.parse(f).findall('.//t:UnitTestResult',ns):
        if r.get('outcome')=='Failed':
            m=r.find('.//t:Message',ns)
            msg=((m.text or '')[:200].replace('\n',' ')) if m is not None else ''
            if 'POSTGRES' in msg.upper() and ('Skip' in msg or 'must name' in msg or 'required' in msg): continue
            print('FAILED',f.split('/')[1],r.get('testName'),'|',msg)
PY
