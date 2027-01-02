-- 法人番号の一括ファイルを SQLite に入れるためのテーブル。
-- 列の並びは houjin の CSV 出力（Web-API Ver.4 の XML 要素順）と同じ。
-- SQLite には日付型と真偽値型がないので、日付は YYYY-MM-DD の文字列、correct・latest・hihyoji は 0 / 1 の整数で持つ。

-- 現在の状態（法人番号ごとに 1 行）。全件ファイルで作り、差分ファイルで上書きしていく。
CREATE TABLE corporations (
    sequence_number            INTEGER,
    corporate_number           TEXT     NOT NULL PRIMARY KEY,
    process                    TEXT     NOT NULL,
    correct                    INTEGER  NOT NULL,
    update_date                TEXT,
    change_date                TEXT,
    name                       TEXT,
    name_image_id              TEXT,
    kind                       TEXT,
    prefecture_name            TEXT,
    city_name                  TEXT,
    street_number              TEXT,
    address_image_id           TEXT,
    prefecture_code            TEXT,
    city_code                  TEXT,
    post_code                  TEXT,
    address_outside            TEXT,
    address_outside_image_id   TEXT,
    close_date                 TEXT,
    close_cause                TEXT,
    successor_corporate_number TEXT,
    change_cause               TEXT,
    assignment_date            TEXT,
    latest                     INTEGER  NOT NULL,
    en_name                    TEXT,
    en_prefecture_name         TEXT,
    en_city_name               TEXT,
    en_address_outside         TEXT,
    furigana                   TEXT,
    hihyoji                    INTEGER  NOT NULL
);

-- 差分ファイルの全行をそのまま貯める（任意）。どの差分ファイルの行かを source_date に持つ。
CREATE TABLE corporation_diff_rows (
    source_date                TEXT     NOT NULL,
    sequence_number            INTEGER,
    corporate_number           TEXT     NOT NULL,
    process                    TEXT     NOT NULL,
    correct                    INTEGER  NOT NULL,
    update_date                TEXT,
    change_date                TEXT,
    name                       TEXT,
    name_image_id              TEXT,
    kind                       TEXT,
    prefecture_name            TEXT,
    city_name                  TEXT,
    street_number              TEXT,
    address_image_id           TEXT,
    prefecture_code            TEXT,
    city_code                  TEXT,
    post_code                  TEXT,
    address_outside            TEXT,
    address_outside_image_id   TEXT,
    close_date                 TEXT,
    close_cause                TEXT,
    successor_corporate_number TEXT,
    change_cause               TEXT,
    assignment_date            TEXT,
    latest                     INTEGER  NOT NULL,
    en_name                    TEXT,
    en_prefecture_name         TEXT,
    en_city_name               TEXT,
    en_address_outside         TEXT,
    furigana                   TEXT,
    hihyoji                    INTEGER  NOT NULL
);
CREATE INDEX corporation_diff_rows_source_date ON corporation_diff_rows (source_date);
CREATE INDEX corporation_diff_rows_corporate_number ON corporation_diff_rows (corporate_number);
