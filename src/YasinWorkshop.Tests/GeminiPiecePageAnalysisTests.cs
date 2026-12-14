using System.Net;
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

    [Fact]
    public void GeminiModelSelection_Prefers38Then35LiteAndNever25()
    {
        var selected38 = GeminiPiecePageImageProvider.SelectGenerateContentModel(
            new[]
            {
                "models/gemini-3.5-flash-lite",
                "models/gemini-2.5-flash",
                "models/gemini-3.8-flash"
            });

        Assert.Equal("gemini-3.8-flash", selected38);

        var selected35 = GeminiPiecePageImageProvider.SelectGenerateContentModel(
            new[]
            {
                "models/gemini-2.5-flash",
                "models/gemini-3.5-flash-lite"
            });

        Assert.Equal("gemini-3.5-flash-lite", selected35);

        var selected25Only = GeminiPiecePageImageProvider.SelectGenerateContentModel(
            new[] { "models/gemini-2.5-flash" });

        Assert.Null(selected25Only);
    }

    [Fact]
    public void CustomerPiecePageAnalysisService_DetectsJPEGFromBytes()
    {
        var detected = CustomerPiecePageAnalysisService.DetectSupportedMimeType(
            new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });

        Assert.Equal("image/jpeg", detected);
    }

    [Fact]
    public void CustomerPiecePageAnalysisService_DetectsPNGFromBytes()
    {
        var detected = CustomerPiecePageAnalysisService.DetectSupportedMimeType(
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        Assert.Equal("image/png", detected);
    }

    [Fact]
    public void CustomerPiecePageAnalysisService_DetectsWebPFromBytes()
    {
        var detected = CustomerPiecePageAnalysisService.DetectSupportedMimeType(
            new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 });

        Assert.Equal("image/webp", detected);
    }

    [Fact]
    public void CustomerPiecePageAnalysisService_RejectsRealTextAsImage()
    {
        var detected = CustomerPiecePageAnalysisService.DetectSupportedMimeType(
            Encoding.UTF8.GetBytes("%PDF-1.7"));

        Assert.Null(detected);
    }

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("text/plain")]
    [InlineData("")]
    public void CustomerPiecePageAnalysisService_RejectsUnsupportedMimeTypes(string mimeType)
    {
        Assert.False(CustomerPiecePageAnalysisService.IsSupportedMimeType(mimeType));
    }

    [Theory]
    [InlineData(401, "API key not valid", "provider-invalid-key")]
    [InlineData(404, "model not found", "provider-model-unavailable")]
    [InlineData(429, "RESOURCE_EXHAUSTED quota exceeded", "provider-quota")]
    [InlineData(400, "response_schema is unsupported", "provider-schema-unsupported")]
    [InlineData(400, "inline_data has invalid mime type", "provider-payload-invalid")]
    [InlineData(413, "request entity too large", "provider-payload-invalid")]
    [InlineData(504, "gateway timeout", "provider-timeout")]
    [InlineData(502, "bad gateway", "provider-network")]
    public void GeminiErrorClassification_IsExplicit(
        int statusCode,
        string responseBody,
        string expectedCode)
    {
        var error = GeminiPiecePageImageProvider.ClassifyGeminiError(
            (HttpStatusCode)statusCode,
            responseBody);

        Assert.Equal(expectedCode, error.Code);
        Assert.Equal(statusCode, error.ProviderStatusCode);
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

        await using var stream = new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });
        var result = await service.AnalyzeAsync(stream, "image/jpeg", CancellationToken.None);

        Assert.Equal(2, result.Rows.Count);
        Assert.Equal("clear", result.Rows[0].Status);
        Assert.Equal("review", result.Rows[1].Status);
    }
}
