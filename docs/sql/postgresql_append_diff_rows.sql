-- 差分ファイルの全行（過去情報の行も含む）を corporation_diff_rows に追記する（任意）:
--   houjin file diff_20261208.zip -f csv | psql -v source_date=2026-12-08 -f postgresql_append_diff_rows.sql
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE staging (LIKE corporations) ON COMMIT DROP;
\copy staging FROM pstdin WITH (FORMAT csv, HEADER true)
DELETE FROM corporation_diff_rows WHERE source_date = :'source_date';  -- 同じファイルを 2 回入れても重複しないように
INSERT INTO corporation_diff_rows SELECT :'source_date', * FROM staging;
COMMIT;
