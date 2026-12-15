namespace HoujinBangou.Tests;

public class CorporateNumberTests
{
    [Theory]
    [InlineData("7000012050002")]
    [InlineData("1180301018771")]
    [InlineData("5111101000006")] // 機能解説書のリクエスト例
    [InlineData("4111101000007")]
    public void Valid_numbers(string number) => Assert.True(CorporateNumber.IsValid(number));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("700001205000")]
    [InlineData("70000120500021")]
    [InlineData("8000012050002")] // チェックデジット違い
    [InlineData("700001205000a")]
    [InlineData("７000012050002")] // 全角
    public void Invalid_numbers(string? number) => Assert.False(CorporateNumber.IsValid(number));
}
