-- 差分ファイルを corporations に反映する。houjin の CSV 出力を sqlite3 の標準入力に流し込む:
--   houjin file diff_20261208.zip --latest-only -f csv | sqlite3 houjin.db ".read sqlite_apply_diff.sql"
-- --latest-only で法人ごとに最新の 1 行だけにしてあるので、法人番号で置き換えるだけでよい。
.bail on
BEGIN;
-- .import は空の項目を空文字列として入れるので、一時テーブルに取り込んでから NULL に直して移す。
CREATE TEMP TABLE staging AS SELECT * FROM corporations LIMIT 0;
.import --csv --skip 1 --schema temp /dev/stdin staging
DELETE FROM corporations WHERE corporate_number IN (SELECT corporate_number FROM staging);
INSERT INTO corporations SELECT
    NULLIF(sequence_number, ''),
    NULLIF(corporate_number, ''),
    NULLIF(process, ''),
    NULLIF(correct, ''),
    NULLIF(update_date, ''),
    NULLIF(change_date, ''),
    NULLIF(name, ''),
    NULLIF(name_image_id, ''),
    NULLIF(kind, ''),
    NULLIF(prefecture_name, ''),
    NULLIF(city_name, ''),
    NULLIF(street_number, ''),
    NULLIF(address_image_id, ''),
    NULLIF(prefecture_code, ''),
    NULLIF(city_code, ''),
    NULLIF(post_code, ''),
    NULLIF(address_outside, ''),
    NULLIF(address_outside_image_id, ''),
    NULLIF(close_date, ''),
    NULLIF(close_cause, ''),
    NULLIF(successor_corporate_number, ''),
    NULLIF(change_cause, ''),
    NULLIF(assignment_date, ''),
    NULLIF(latest, ''),
    NULLIF(en_name, ''),
    NULLIF(en_prefecture_name, ''),
    NULLIF(en_city_name, ''),
    NULLIF(en_address_outside, ''),
    NULLIF(furigana, ''),
    NULLIF(hihyoji, '')
FROM staging;
COMMIT;
