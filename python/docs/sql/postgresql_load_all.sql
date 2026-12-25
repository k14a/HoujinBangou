-- 全件ファイルで corporations を作り直す（初回や、月末の全件ファイルで取り直すとき）:
--   houjin file 00_zenkoku_all_20261130.zip -f csv | psql -f postgresql_load_all.sql
\set ON_ERROR_STOP on
BEGIN;
TRUNCATE corporations;
\copy corporations FROM pstdin WITH (FORMAT csv, HEADER true)
COMMIT;
