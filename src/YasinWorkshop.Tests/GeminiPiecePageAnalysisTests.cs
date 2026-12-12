using System.Text;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class GeminiPiecePageAnalysisTests
{
    [Fact]
    public void ParseGeminiResponse_ConvertsStructuredJsonToPieceRows()
    {
        var providerJson = """
        {
          "candidates": [
            {
              "content": {
                "parts": [
                  {
                    "text": "{\"rows\":[{\"rowOrder\":1,\"name\":\"محمد علي\",\"pageNumber\":\"12\",\"status\":\"clear\"},{\"rowOrder\":2,\"name\":\"سعيد\",\"pageNumber\":\"\",\"status\":\"review\"}]}"
                  }
                ]
              }
            }
          ]
        }
        """;

        var result = GeminiPiecePageImageProvider.ParseGeminiResponse(providerJson);

        Assert.Equal(2, result.Rows.Count);
        Assert.Equal("محمد علي", result.Rows[0].Name);
        Assert.Equal("12", result.Rows[0].PageNumber);
        Assert.Equal("clear", result.Rows[0].Status);
        Assert.Equal("uncertain", result.Rows[1].Status);
    }

    [Fact]
    public void ParseGeminiResponse_InvalidJsonThrowsWithoutFakingRows()
    {
        var providerJson = """
        {
          "candidates": [
            {
              "content": {
                "parts": [
                  { "text": "هذا ليس JSON" }
                ]
              }
            }
          ]
        }
        """;

        Assert.Throws<PiecePageAnalysisProviderException>(() =>
            GeminiPiecePageImageProvider.ParseGeminiResponse(providerJson));
    }

    [Fact]
    public void ParseGeminiResponse_NormalizesUnknownStatusToUncertain()
    {
        var providerJson = """
        {
          "candidates": [
            {
              "content": {
                "parts": [
                  { "text": "{\"rows\":[{\"rowOrder\":1,\"name\":\"أحمد\",\"pageNumber\":\"A-3\",\"status\":\"unknown\"}]}" }
                ]
              }
            }
          ]
        }
        """;

        var result = GeminiPiecePageImageProvider.ParseGeminiResponse(providerJson);

        Assert.Single(result.Rows);
        Assert.Equal("uncertain", result.Rows[0].Status);
    }

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/webp")]
    public void CustomerPiecePageAnalysisService_AcceptsSupportedMimeTypes(string mimeType)
    {
        Assert.True(CustomerPiecePageAnalysisService.IsSupportedMimeType(mimeType));
    }

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("text/plain")]
    [InlineData("")]
    public void CustomerPiecePageAnalysisService_RejectsUnsupportedMimeTypes(string mimeType)
    {
        Assert.False(CustomerPiecePageAnalysisService.IsSupportedMimeType(mimeType));
    }

    [Fact]
    public async Task FakeProvider_ReturnsRowsWithoutBusinessWrites()
    {
        var provider = new FakePiecePageImageProvider(new PiecePageAnalysisResponse(
        [
            new PiecePageAnalysisRow(1, "محمد", "10", "clear"),
            new PiecePageAnalysisRow(2, "خالد", "11", "review")
        ]));
        var service = new CustomerPiecePageAnalysisService(provider);

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("fake-image"));
        var result = await service.AnalyzeAsync(stream, "image/jpeg", CancellationToken.None);

        Assert.Equal(2, result.Rows.Count);
        Assert.Equal("clear", result.Rows[0].Status);
        Assert.Equal("review", result.Rows[1].Status);
    }
}
