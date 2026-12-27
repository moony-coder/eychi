#!/usr/bin/env bash
# Turns the console test log into GitHub annotations and a job summary. It only reports: the test step decides pass or fail.
# Usage: ci-test-report.sh <log> <job name>
log="$1"
out="${GITHUB_STEP_SUMMARY:-/dev/stdout}"

if [ ! -f "$log" ]; then
  echo "::error::$2: no test log, so the tests did not run (see the build steps above)"
  echo "### $2: tests did not run" >> "$out"
  exit 0
fi

count() { grep -cE "$1" "$log" || true; }
pass=$(count '^ *(PASS|ok) ')
fail=$(count '^ *FAIL ')
xfail=$(count '^XFAIL ')
xpass=$(count '^XPASS ')
skip=$(count '^SKIP ')

{
  echo "### $2 tests"
  echo "| passed | failed | known defects (XFAIL) | unexpectedly fixed (XPASS) | skipped |"
  echo "|---|---|---|---|---|"
  echo "| $pass | $fail | $xfail | $xpass | $skip |"
  if grep -qE '^ *FAIL |^XFAIL |^XPASS |^SKIP |^Unhandled' "$log"; then
    echo
    echo '```'
    grep -E '^ *FAIL |^XFAIL |^XPASS |^SKIP |^Unhandled' "$log" | head -n 100
    echo '```'
  fi
} >> "$out"

grep -E '^ *FAIL |^XPASS |^Unhandled' "$log" | head -n 9 | while IFS= read -r line; do echo "::error::$2: $line"; done
[ "$xfail" -gt 0 ] && echo "::warning::$2: $xfail known defect checks are still failing (XFAIL, listed in the job summary)"
grep -q '^ALL PASS' "$log" || echo "::error::$2: the test run did not end with ALL PASS"
exit 0
