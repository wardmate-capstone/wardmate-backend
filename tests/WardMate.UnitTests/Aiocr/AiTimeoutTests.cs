using System.Text.Json;
using Microsoft.Extensions.Configuration;
using WardMate.Services.AIOCR.Infrastructure;

namespace WardMate.UnitTests.Aiocr;

// AI-TIMEOUT-01: deadline Gemini < HttpClient < YARP ai-ocr < FE (180s) < ingress ACA (~240s),
// để BE trả 504 ai.timeout trước khi gateway/client tự cắt kết nối.
public sealed class AiTimeoutTests
{
    private const int FrontendSeconds = 180, IngressSeconds = 240;

    private static IConfiguration Config(string? value) => new ConfigurationBuilder()
        .AddInMemoryCollection(value is null ? [] : new Dictionary<string, string?> { ["Gemini:TotalTimeoutSeconds"] = value }).Build();

    [Theory]
    [InlineData(null, 150)]
    [InlineData("120", 120)]
    [InlineData("180", 155)]
    [InlineData("3", 10)]
    public void Total_timeout_defaults_to_150_and_stays_below_http_client(string? value, int expected)
    {
        Assert.Equal(expected, GeminiAssistant.TotalTimeoutSeconds(Config(value)));
        Assert.True(GeminiAssistant.TotalTimeoutSeconds(Config(value)) < GeminiAssistant.HttpClientTimeoutSeconds);
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Production.json")]
    public void Gateway_ai_cluster_waits_longer_than_backend_but_less_than_frontend(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WardMate.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "src", "Gateways", "WardMate.YarpGateway", file)),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var timeout = TimeSpan.Parse(json.RootElement.GetProperty("ReverseProxy").GetProperty("Clusters").GetProperty("ai-ocr")
            .GetProperty("HttpRequest").GetProperty("ActivityTimeout").GetString()!);
        Assert.True(timeout.TotalSeconds > GeminiAssistant.HttpClientTimeoutSeconds);
        Assert.True(timeout.TotalSeconds < FrontendSeconds);
        Assert.True(FrontendSeconds < IngressSeconds);
    }
}
