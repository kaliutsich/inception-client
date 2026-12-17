#!/usr/bin/env python3
"""Report real merged coverage counts; fail on missing instrumentation or opt-in thresholds."""
import os, sys, xml.etree.ElementTree as ET
root = ET.parse(sys.argv[1]).getroot()
rows = []
for label, key, threshold in [('Line', 'lines', 'COVERAGE_MIN_LINE'), ('Branch', 'branches', 'COVERAGE_MIN_BRANCH')]:
    covered, total = int(root.attrib[key+'-covered']), int(root.attrib[key+'-valid'])
    if total <= 0 or covered <= 0 or covered > total:
        raise SystemExit(f'Invalid or empty {label.lower()} coverage: {covered}/{total}')
    percent = 100 * covered / total
    minimum = float(os.getenv(threshold, '0') or '0')
    if not 0 <= minimum <= 100:
        raise SystemExit(f'Invalid threshold {threshold}: {minimum}')
    rows.append((label, covered, total, percent, minimum))
lines = ['## .NET code coverage (merged)', '', '| Metric | Covered / total | Coverage | Minimum |', '|---|---:|---:|---:|']
for label, covered, total, percent, minimum in rows:
    lines.append(f'| {label} | {covered}/{total} | {percent:.2f}% | {minimum:g}% |')
lines += ['', 'Production .NET assembly only; test harness source excluded. Includes API, persistence and available internal/browser checks.']
report = '\n'.join(lines)+'\n'
print(report)
if os.getenv('GITHUB_STEP_SUMMARY'):
    with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf-8') as file: file.write(report)
if any(percent < minimum for _, _, _, percent, minimum in rows):
    raise SystemExit('Coverage quality gate failed')
