#!/usr/bin/env bash
# C# 版と Python 版の houjin に同じ入力を通し、出力が一致するかを比べる。
# CSV はバイト単位、JSON は内容（パース結果）で比べる。
# C# 版は JSON の一部の文字（& " や JIS 第一・第二水準外の文字など）を \uXXXX にエスケープするため、バイト単位では比べない。
#
# 使い方: scripts/compare_with_csharp.sh <C# 版 houjin のコマンド> [追加の入力ファイル...]
#   例: scripts/compare_with_csharp.sh "dotnet ../HoujinBangou/src/HoujinBangou.Cli/bin/Release/net10.0/houjin.dll"
set -u
CS=$1; shift
PY=${PY:-houjin}
DATA=$(dirname "$0")/../tests/data
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
fail=0

check() {
  $CS "$@" >"$tmp/cs" 2>/dev/null; local a=$?
  $PY "$@" >"$tmp/py" 2>/dev/null; local b=$?
  local same
  if [[ " $* " == *" csv "* ]]; then
    cmp -s "$tmp/cs" "$tmp/py" && same=1 || same=0
  else
    python3 -c "import json,sys; sys.exit(json.load(open(sys.argv[1])) != json.load(open(sys.argv[2])))" "$tmp/cs" "$tmp/py" \
      && same=1 || same=0
  fi
  if [[ $same == 1 && $a == "$b" ]]; then echo "OK    $*"; else echo "DIFF  $* (exit $a / $b)"; fail=1; fi
}

for f in "$DATA"/num_two.xml "$DATA"/empty.xml "$DATA"/diff_page1.xml; do
  check convert "$f"; check convert "$f" -f csv
done
for f in "$DATA"/bulk/*.csv "$DATA"/bulk/*.xml "$DATA"/bulk/signed/*.zip "$@"; do
  check file "$f"; check file "$f" -f csv
done
csv="$DATA/bulk/saitama_all_utf8_head.csv"
check file "$csv" --kind 02 -f csv
check file "$csv" --address 11207 -f csv
check file "$csv" --name 裁判所 --kind 01 -f csv
check file "$csv" --exclude-closed --exclude-hihyoji -f csv
check file "$DATA/bulk/diff_utf8_excerpt.csv" --latest-only -f csv

# check（日付の計算と文言）。CSV でも JSON でもないので、出力をバイト単位で比べる
check_text() {
  $CS check "$@" >"$tmp/cs" 2>&1; local a=$?
  $PY check "$@" >"$tmp/py" 2>&1; local b=$?
  if cmp -s "$tmp/cs" "$tmp/py" && [[ $a == "$b" ]]; then echo "OK    check $*"; else echo "DIFF  check $* (exit $a / $b)"; fail=1; fi
}
mkdir -p "$tmp/c"
cp "$DATA/bulk/diff_utf8_excerpt.csv" "$tmp/c/diff_20261209.csv"
touch "$tmp/c/00_zenkoku_all_20261130.zip" "$tmp/c/diff_20261201.zip" "$tmp/c/diff_20261127.zip" "$tmp/c/diff_20261205.zip"
check_text "$tmp/c" --today 2026-12-15
check_text "$tmp/c" --today 2027-01-20 --until 2027-01-19
check_text "$tmp/c" --all-date 2026-12-08 --until 2026-12-09 --verify
exit $fail
