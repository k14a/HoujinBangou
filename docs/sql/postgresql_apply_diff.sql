-- 差分ファイルを corporations に反映する。houjin の CSV 出力を psql の標準入力に流し込む:
--   houjin file diff_20261208.zip --latest-only -f csv | psql -f postgresql_apply_diff.sql
-- --latest-only で法人ごとに最新の 1 行だけにしてあるので、法人番号で置き換えるだけでよい。
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE staging (LIKE corporations) ON COMMIT DROP;
\copy staging FROM pstdin WITH (FORMAT csv, HEADER true)
DELETE FROM corporations c USING staging s WHERE c.corporate_number = s.corporate_number;
INSERT INTO corporations SELECT * FROM staging;
COMMIT;
