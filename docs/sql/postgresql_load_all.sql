-- 全件ファイルで corporations を作り直す（初回や、月末の全件ファイルで取り直すとき）:
--   houjin file 00_zenkoku_all_20261130.zip -f csv | psql -f postgresql_load_all.sql
\set ON_ERROR_STOP on
BEGIN;
TRUNCATE corporations;
\copy corporations FROM pstdin WITH (FORMAT csv, HEADER true)
-- houjin が失敗して CSV が空のときは、ここで止めて元のデータを残す。
CREATE TEMP TABLE csv_check (row_count bigint NOT NULL, CONSTRAINT csv_is_empty CHECK (row_count > 0)) ON COMMIT DROP;
INSERT INTO csv_check SELECT COUNT(*) FROM corporations;
COMMIT;
