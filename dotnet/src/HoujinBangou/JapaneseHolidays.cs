namespace HoujinBangou;

/// <summary>
/// 日本の祝日（「国民の祝日に関する法律」による休日）。差分ファイルの提供日を求めるために使う。
/// </summary>
/// <remarks>
/// 2022 年以降の現行法で計算する（東京オリンピックで祝日が移動した 2020・2021 年などには対応しない）。
/// 春分の日・秋分の日は天文計算による近似式で求める（正式には前年 2 月の官報で決まる）。
/// 法律が改正された場合は、このクラスを直す必要がある。
/// </remarks>
public static class JapaneseHolidays {
    /// <summary>計算できる最初の年。</summary>
    public const int MinYear = 2022;

    /// <summary>計算できる最後の年（春分・秋分の近似式が使える範囲）。</summary>
    public const int MaxYear = 2099;

    /// <summary>指定した日が祝日・振替休日・国民の休日なら true。</summary>
    public static bool IsHoliday(DateOnly date) => GetHolidays(date.Year).ContainsKey(date);

    /// <summary>指定した年の祝日・振替休日・国民の休日と、その名前。</summary>
    public static IReadOnlyDictionary<DateOnly, string> GetHolidays(int year) {
        if (year is < MinYear or > MaxYear) {
            throw new ArgumentOutOfRangeException(nameof(year), year, $"祝日は {MinYear}〜{MaxYear} 年のみ計算できます。");
        }

        var holidays = new SortedDictionary<DateOnly, string> {
            [new DateOnly(year, 1, 1)] = "元日",
            [NthMonday(year, 1, 2)] = "成人の日",
            [new DateOnly(year, 2, 11)] = "建国記念の日",
            [new DateOnly(year, 2, 23)] = "天皇誕生日",
            [new DateOnly(year, 3, VernalEquinoxDay(year))] = "春分の日",
            [new DateOnly(year, 4, 29)] = "昭和の日",
            [new DateOnly(year, 5, 3)] = "憲法記念日",
            [new DateOnly(year, 5, 4)] = "みどりの日",
            [new DateOnly(year, 5, 5)] = "こどもの日",
            [NthMonday(year, 7, 3)] = "海の日",
            [new DateOnly(year, 8, 11)] = "山の日",
            [NthMonday(year, 9, 3)] = "敬老の日",
            [new DateOnly(year, 9, AutumnalEquinoxDay(year))] = "秋分の日",
            [NthMonday(year, 10, 2)] = "スポーツの日",
            [new DateOnly(year, 11, 3)] = "文化の日",
            [new DateOnly(year, 11, 23)] = "勤労感謝の日",
        };

        // 国民の休日: 前日と翌日が祝日に挟まれた平日（9 月の敬老の日と秋分の日の間で起きる）
        foreach (var date in holidays.Keys.ToList()) {
            var next = date.AddDays(1);
            if (holidays.ContainsKey(date.AddDays(2)) && !holidays.ContainsKey(next) && next.DayOfWeek != DayOfWeek.Sunday) {
                holidays[next] = "国民の休日";
            }
        }

        // 振替休日: 祝日が日曜日のとき、その後の最初の祝日でない日
        foreach (var date in holidays.Keys.Where(d => d.DayOfWeek == DayOfWeek.Sunday).ToList()) {
            var substitute = date.AddDays(1);
            while (holidays.ContainsKey(substitute)) {
                substitute = substitute.AddDays(1);
            }

            holidays[substitute] = "振替休日";
        }

        return holidays;
    }

    private static DateOnly NthMonday(int year, int month, int n) {
        var first = new DateOnly(year, month, 1);
        var offset = ((int)DayOfWeek.Monday - (int)first.DayOfWeek + 7) % 7;
        return first.AddDays(offset + 7 * (n - 1));
    }

    // 1980〜2099 年に使える近似式
    private static int VernalEquinoxDay(int year) =>
        (int)Math.Floor(20.8431 + 0.242194 * (year - 1980) - Math.Floor((year - 1980) / 4.0));

    private static int AutumnalEquinoxDay(int year) =>
        (int)Math.Floor(23.2488 + 0.242194 * (year - 1980) - Math.Floor((year - 1980) / 4.0));
}
