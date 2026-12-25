using Custom.EntityFrameworkCore.Oracle11g.Storage;

namespace Custom.EntityFrameworkCore.Oracle11g.UnitTests;

public class OracleNamingTests
{
    [Theory]
    [InlineData("minAge", "minAge")]
    [InlineData(":p0", "p0")]
    [InlineData("date", "p_date")]
    [InlineData("LEVEL", "p_LEVEL")]
    [InlineData("__id_0", "p___id_0")]
    public void 參數名稱(string name, string expected)
        => Assert.Equal(expected, OracleNaming.ToParameterName(name));

    [Theory]
    [InlineData("最小年齡")]
    [InlineData("thisIsAVeryLongParameterNameThatOracleRejects")]
    public void 不安全的參數名稱要換成30字元內的英數名稱(string name)
    {
        var result = OracleNaming.ToParameterName(name);

        Assert.Matches("^[A-Za-z][A-Za-z0-9_]{0,29}$", result);
        Assert.Equal(result, OracleNaming.ToParameterName(name));
    }

    [Fact]
    public void 識別字30字元內保持原樣()
        => Assert.Equal(new string('A', 30), OracleNaming.ToIdentifier(new string('A', 30)));

    [Fact]
    public void 識別字太長要縮短_而且不可撞名()
    {
        var a = OracleNaming.ToIdentifier(new string('A', 40) + "1");
        var b = OracleNaming.ToIdentifier(new string('A', 40) + "2");

        Assert.True(a.Length <= 30);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void 識別字不可含雙引號()
        => Assert.Throws<ArgumentException>(() => OracleNaming.ToIdentifier("a\"b"));
}
