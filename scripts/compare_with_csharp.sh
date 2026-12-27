#!/usr/bin/env bash
# C# 版と Python 版の houjin に同じ入力を通し、出力が一致するかを比べる。
# CSV はバイト単位、JSON は内容（パース結果）で比べる。
# C# 版は JSON の一部の文字（& " や JIS 第一・第二水準外の文字など）を \uXXXX にエスケープするため、バイト単位では比べない。
#
# 使い方: scripts/compare_with_csharp.sh [追加の入力ファイル...]
#   先に C# 版を Release でビルドし（dotnet/ で dotnet build -c Release）、Python 版を入れておく（python/ で pip install -e .）。
#   別の場所の houjin を使うときは、環境変数 CS（C# 版）・PY（Python 版）でコマンドを指定する。
set -u
ROOT=$(cd "$(dirname "$0")/.." && pwd)
CS=${CS:-dotnet $ROOT/dotnet/src/HoujinBangou.Cli/bin/Release/net10.0/houjin.dll}
PY=${PY:-houjin}
DATA=$ROOT/testdata
# 起動できないまま比べると「両方とも空」で一致してしまうので、先に確かめる
for cmd in "$CS" "$PY"; do
  $cmd --help >/dev/null || { echo "起動できません: $cmd" >&2; exit 2; }
done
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
# テスト専用の鍵による署名なので、「国税庁の鍵による署名ではありません」になる
check_text "$DATA/bulk/signed/diff_20261208.zip" --all-date 2026-12-07 --until 2026-12-08 --today 2026-12-09 --verify
# --api は、API を呼ばずに終わる場合（突き合わせるファイルがない、アプリケーションID がない）だけを比べる
HOUJIN_BANGOU_APP_ID=dummy check_text "$tmp/c" --all-date 2026-12-10 --until 2026-12-11 --api
HOUJIN_BANGOU_APP_ID='' check_text "$tmp/c" --all-date 2026-12-08 --until 2026-12-09 --api

# 法人番号の一覧ファイル（--list）。標準エラーの文言も含めてバイト単位で比べる
check_list() {
  $CS "$@" >"$tmp/cs" 2>&1; local a=$?
  $PY "$@" >"$tmp/py" 2>&1; local b=$?
  if cmp -s "$tmp/cs" "$tmp/py" && [[ $a == "$b" ]]; then echo "OK    $*"; else echo "DIFF  $* (exit $a / $b)"; fail=1; fi
}
check_list --version
printf '名称,法人番号\n"a, b",1000020112071\nb,7.00001E+12\n"c\nc",8000012050002\nd,\ne,1000020112071\n\nf,7000012050002\ng\nh,1000013050031\n' >"$tmp/list.csv"
iconv -f UTF-8 -t CP932 "$tmp/list.csv" >"$tmp/list_sjis.csv"
tr ',' '\t' <"$tmp/list.csv" | iconv -f UTF-8 -t UTF-16 >"$tmp/list_utf16.tsv"
printf '1000020112071\n1000013050031\n' >"$tmp/plain.csv"
printf '[{"id": "1000020112071"}, {"id": 1000013050031}, {"id": null}, {"x": 1.50}, {"id": [1]}, 12.50, true]' >"$tmp/list.json"
printf '[' >"$tmp/broken.json"
python3 -c "
for i in range(1, 1002):
    b = f'{i:012d}'
    print(str(9 - sum(int(c) * (1 + n % 2) for n, c in enumerate(reversed(b))) % 9) + b)" >"$tmp/many.csv"
for l in list.csv list_sjis.csv list_utf16.tsv plain.csv many.csv; do
  check_list file "$csv" --list "$tmp/$l" -f csv
  check_list file "$csv" --list "$tmp/$l" -f tsv --kind 02
done
check_list file "$csv" --list "$tmp/list.json" --column id -f csv
check_list file "$csv" --list "$tmp/list.json"
check_list file "$csv" --list "$tmp/list.csv" --column 番号
check_list file "$csv" --list "$tmp/broken.json"
check_list num --list "$tmp/many.csv"
check_list num --list "$tmp/many.csv" --history

# 会社名の一覧から法人番号を探す（match）
m="$DATA/match"
printf '[{"name": "架空工業", "address": "府中市"}, {"name": 1.50}, {"name": null}]' >"$tmp/names.json"
for f in csv tsv; do
  check_list match "$m/00_zenkoku_all_20261130.csv" "$m/diff_20261201.csv" --list "$m/list.csv" -f $f
  check_list match "$m/00_zenkoku_all_20261130.csv" --list "$tmp/names.json" -f $f --max-candidates 1
done
check match "$m/00_zenkoku_all_20261130.csv" "$m/diff_20261201.csv" --list "$m/list.csv"
check_list match "$csv" --list "$tmp/list.csv" -f csv
check_list match "$csv" --list "$tmp/list.csv" --name-column x
check_list match "$csv" --list "$csv"

# 形式の違うファイル・途中で切れたファイル。標準エラーの文言も含めて比べる
b="$tmp/bad"; mkdir "$b"
: >"$b/empty.csv"; : >"$b/empty.xml"; : >"$b/empty.zip"
printf '日付,金額\n2026-12-01,100\n' >"$b/other.csv"
printf '<!DOCTYPE html><html><body>404</body></html>' | tee "$b/page.zip" "$b/page.csv" >"$b/page.xml"
printf '<?xml version="1.0"?><rss/>' >"$b/rss.xml"
cp "$csv" "$b/csv.xml"; cp "$csv" "$b/csv.zip"; cp "$DATA/num_two.xml" "$b/xml.csv"
cp "$DATA/bulk/signed/diff_20261208.zip" "$b/zip.csv"
head -c -60 "$csv" >"$b/cut.csv"
head -c -200 "$DATA/bulk/saitama_all_xml_head.xml" >"$b/cut.xml"
head -c 5000 "$DATA/bulk/signed/diff_20261208.zip" >"$b/cut.zip"
sed 's/1000012160013/1.00001E+12/' "$csv" >"$b/excel.csv"
$CS file "$csv" -f csv >"$b/houjin_output.csv"
python3 -c "
import sys, zipfile
for name, entry in (('nodata.zip', 'a.txt'), ('nested.zip', 'a.zip'), ('office.zip', '[Content_Types].xml'), ('othercsv.zip', 'a.csv')):
    with zipfile.ZipFile(f'{sys.argv[1]}/{name}', 'w') as z:
        z.writestr(entry, 'x,y')" "$b"
for f in "$b"/* "$tmp/list.csv" "$tmp/plain.csv" "$tmp/list.json"; do
  check_list file "$f" -f csv
done
for f in "$b"/*.xml "$b"/*.zip "$csv"; do check_list convert "$f"; done
for f in "$b"/*.csv "$b/cut.zip" "$csv"; do check_list file "$csv" --list "$f" -f csv; done
check_list file "$csv" "$b/other.csv" -f csv
check_list file "$csv" --encoding sjis -f csv

# diff の期間のチェック。API を呼ぶ前にエラーになるので、アプリケーションID はダミーでよい
export HOUJIN_BANGOU_APP_ID=dummy
check_list diff --from 2026-10-01 --to 2026-11-20
check_list diff --from 2026-10-01 --to 2026-12-01 --all
check_list diff --from 2026-12-02 --to 2026-12-01

# 雛形（template）。作ったファイルもバイト単位で比べる
check_template() {
  local t="$tmp/template.$1"
  rm -f "$t"
  $CS template "$t" "${@:2}" >"$tmp/cs" 2>&1; mv "$t" "$t.cs"
  $PY template "$t" "${@:2}" >"$tmp/py" 2>&1
  if cmp -s "$tmp/cs" "$tmp/py" && cmp -s "$t.cs" "$t"; then echo "OK    template .$*"; else echo "DIFF  template .$*"; fail=1; fi
}
for ext in csv tsv json; do
  check_template $ext --names
  check_list match "$m/00_zenkoku_all_20261130.csv" --list "$tmp/template.$ext" -f csv
  check_template $ext
  check_list template "$tmp/template.$ext"
  check_list file "$csv" --list "$tmp/template.$ext" -f csv
done
exit $fail
