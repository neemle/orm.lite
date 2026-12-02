#!/usr/bin/env bash
# Diagnostic loop: run the legacy suite, find the test that hung (blame sequence file), skip it, run again.
mkdir -p TestResults
filter="FullyQualifiedName!~DoesNotExistXyz"
for i in $(seq 1 30); do
  dir=TestResults/it$i
  dotnet test tests/Tests/Tests.csproj -c Release --no-build --filter "$filter" \
    --logger "trx;LogFileName=it$i.trx" --results-directory "$dir" \
    --blame-hang-timeout 40s --blame-hang-dump-type none -- xUnit.MaxParallelThreads=1 > "TestResults/it$i.log" 2>&1
  echo "iteration $i exit $?"
  hung=$(python3 - "$dir" <<'PY'
import sys,glob,xml.etree.ElementTree as ET
for f in glob.glob(sys.argv[1]+'/**/Sequence_*.xml',recursive=True):
    for e in ET.parse(f).getroot().iter('Test'):
        if e.get('Completed')=='False': print(e.get('Name').split('(')[0])
PY
)
  if [ -z "$hung" ]; then echo "no hang in iteration $i"; break; fi
  for h in $hung; do echo "HUNG: $h"; filter="$filter&FullyQualifiedName!~$h"; done
done
python3 - <<'PY'
import glob,xml.etree.ElementTree as ET
ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
for f in sorted(glob.glob('TestResults/it*/*.trx')):
    for r in ET.parse(f).findall('.//t:UnitTestResult',ns):
        if r.get('outcome')=='Failed':
            m=r.find('.//t:Message',ns)
            print('FAILED',f.split('/')[1],r.get('testName'),'|',((m.text or '')[:160].replace('\n',' ')) if m is not None else '')
PY
