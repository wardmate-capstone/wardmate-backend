using WardMate.Services.IAM.Infrastructure.Persistence;

namespace WardMate.UnitTests.Iam;

public sealed class AccessContextDisplayNameTests
{
    [Theory]
    [InlineData("Nguyễn Văn A", "mgr01", "Nguyễn Văn A")]
    [InlineData("  Trần Thị B  ", "off02", "Trần Thị B")]
    [InlineData(null, "admin01", "admin01")]
    [InlineData("", "admin01", "admin01")]
    [InlineData("   ", "mgr_ward01", "mgr_ward01")]
    public void Display_name_uses_trimmed_profile_name_or_falls_back_to_username(string? fullName, string username, string expected)
        => Assert.Equal(expected, UserDirectory.DisplayNameOf(fullName, username));
}
