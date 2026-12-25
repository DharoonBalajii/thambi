#!/bin/zsh
# How much memory Thambi uses, and how busy it is, at five moments. Start Thambi, then start this in
# a Terminal window: it says what to do, waits for Enter, measures for ten seconds and prints a
# table at the end. It only looks. It changes nothing, in Thambi or anywhere else.
#
#   scripts/measure-memory.sh          measures Thambi
#   scripts/measure-memory.sh 1234     measures the process with this number instead
#
# "Memory" is what Activity Monitor calls Memory. The targets are those of item 62 and item 73 in
# LEFT-TO-BUILD.md. On Windows: windows/scripts/measure-memory.ps1.
set -e
pid=${1:-$(pgrep -x Thambi | head -1 || true)}
if [[ -z $pid ]] || ! kill -0 $pid 2>/dev/null; then
  print "Thambi is not running. Start it first, then start this again."
  exit 1
fi
if (( $(pgrep -x Thambi | wc -l) > 1 )) && [[ -z $1 ]]; then print "More than one Thambi is running. This measures process $pid."; fi

# Now and at the most since it started, in megabytes.
memory() {
  footprint -f bytes --noCategories -p $pid 2>/dev/null \
    | awk '/phys_footprint:/ { now = $2 } /phys_footprint_peak:/ { most = $2 } END { if (now == "") exit 1; printf "%.0f %.0f", now / 1000000, most / 1000000 }'
}
# Processor time used so far, in seconds.
busy() { ps -o time= -p $pid | awk -F: '{ seconds = 0; for (i = 1; i <= NF; i++) seconds = seconds * 60 + $i; print seconds }' }

moments=(
  "Just started|80|Quit Thambi, start it again, close its window, wait a minute"
  "Study window open||Open the study window and look at a page or two"
  "After a spoken question|250|Ask a question out loud and wait until Thambi has finished speaking"
  "With a library of 200 files||Have about 200 files in the library and search for something"
  "After 30 idle minutes|80|Close the study window and leave Thambi alone for 30 minutes"
)
rows=()
print "Five moments, one after the other. Enter measures, s and Enter leaves one out."
for moment in $moments; do
  parts=("${(@s:|:)moment}")
  print "\n${parts[1]}: ${parts[3]}."
  read -r "answer?Press Enter when that is done: " || break
  if [[ $answer == s* ]]; then continue; fi
  # Started again for the first moment: a new process, a new number.
  if ! kill -0 $pid 2>/dev/null; then pid=$(pgrep -x Thambi | head -1 || true); fi
  if [[ -z $pid ]]; then print "Thambi is not running, so I stop here."; break; fi
  print "Measuring for ten seconds. Leave Thambi alone."
  before=$(busy); sleep 10; after=$(busy)
  if ! read -r now most <<< "$(memory)" || [[ -z $now ]]; then print "macOS did not say how much memory it uses."; continue; fi
  processor=$(awk -v a=$before -v b=$after 'BEGIN { printf "%.1f", (b - a) * 10 }')
  target=""; verdict=""
  if [[ -n ${parts[2]} ]]; then
    # While answering is the most it has used; at rest is what it uses now.
    judged=$now; [[ ${parts[2]} == 250 ]] && judged=$most
    target="under ${parts[2]} MB"; (( judged < parts[2] )) && verdict="yes" || verdict="no"
  fi
  rows+=("$(printf '%-28s %8s %12s %11s   %-13s %s' "${parts[1]}" "$now MB" "$most MB" "$processor %" "$target" "$verdict")")
  print "${parts[1]}: $now MB."
done

print
printf '%-28s %8s %12s %11s   %-13s %s\n' "Moment" "Memory" "Most so far" "Processor" "Target" "Met"
print -l -- $rows
print "\nMeasured on macOS $(sw_vers -productVersion), $(sysctl -n machdep.cpu.brand_string), $(( $(sysctl -n hw.memsize) / 1073741824 )) GB, $(date +%Y-%m-%d)."
print "The target after a question is about the most memory used while answering. At rest the processor should be near 0 %."
