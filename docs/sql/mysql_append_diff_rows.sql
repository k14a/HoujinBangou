-- 差分ファイルの全行（過去情報の行も含む）を corporation_diff_rows に追記する（任意）:
--   houjin file diff_20261208.zip -f csv | mysql --local-infile=1 --init-command="SET @source_date = '2026-12-08'" データベース名 -e "source mysql_append_diff_rows.sql"
SET SESSION sql_mode = 'TRADITIONAL';

-- CSV をいったん文字列のまま取り込む。LOAD DATA LOCAL は不正な値があっても警告だけで続けるので、
-- 型や重複の確認は、このあとの INSERT（strict モード）で行う。空の項目は NULL にする。
CREATE TEMPORARY TABLE staging (
    sequence_number            text,
    corporate_number           text,
    process                    text,
    correct                    text,
    update_date                text,
    change_date                text,
    name                       text,
    name_image_id              text,
    kind                       text,
    prefecture_name            text,
    city_name                  text,
    street_number              text,
    address_image_id           text,
    prefecture_code            text,
    city_code                  text,
    post_code                  text,
    address_outside            text,
    address_outside_image_id   text,
    close_date                 text,
    close_cause                text,
    successor_corporate_number text,
    change_cause               text,
    assignment_date            text,
    latest                     text,
    en_name                    text,
    en_prefecture_name         text,
    en_city_name               text,
    en_address_outside         text,
    furigana                   text,
    hihyoji                    text
) DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_bin;
LOAD DATA LOCAL INFILE '/dev/stdin' INTO TABLE staging
    CHARACTER SET utf8mb4
    FIELDS TERMINATED BY ',' OPTIONALLY ENCLOSED BY '"' ESCAPED BY ''
    LINES TERMINATED BY '\r\n'
    IGNORE 1 LINES;

START TRANSACTION;
DELETE FROM corporation_diff_rows WHERE source_date = @source_date;  -- 同じファイルを 2 回入れても重複しないように
INSERT INTO corporation_diff_rows SELECT
    @source_date,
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
DROP TEMPORARY TABLE staging;
