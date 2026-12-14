using System.Text;
using System.Text.Json;

namespace YasinWorkshop.Api.Security;

public sealed record PiecePageAnalysisRow(
    int RowOrder,
    string Name,
    string PageNumber,
    string Status);

public sealed record PiecePageAnalysisResponse(IReadOnlyList<PiecePageAnalysisRow> Rows);

public interface IPiecePageImageProvider
{
    Task<PiecePageAnalysisResponse> AnalyzeAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken cancellationToken);

    Task TestConnectionAsync(CancellationToken cancellationToken);
}

public sealed class GeminiPieceAnalysisOptions
{
    public const string SectionName = "Gemini";

    public string Model { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com";
    public int TimeoutSeconds { get; set; } = 60;
    public long MaxImageBytes { get; set; } = 10 * 1024 * 1024;
}

public sealed class CustomerPiecePageAnalysisService
{
    private readonly IPiecePageImageProvider _provider;

    public CustomerPiecePageAnalysisService(IPiecePageImageProvider provider)
    {
        _provider = provider;
    }

    public Task<PiecePageAnalysisResponse> AnalyzeAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken cancellationToken)
    {
        if (!IsSupportedMimeType(mimeType))
        {
            throw new PiecePageAnalysisValidationException("unsupported-image", "نوع الصورة غير مدعوم.");
        }

        return _provider.AnalyzeAsync(imageStream, mimeType, cancellationToken);
    }

    public Task TestConnectionAsync(CancellationToken cancellationToken)
    {
        return _provider.TestConnectionAsync(cancellationToken);
    }

    public static bool IsSupportedMimeType(string mimeType)
    {
        return mimeType is "image/jpeg" or "image/jpg" or "image/png" or "image/webp";
    }

    public static string? DetectSupportedMimeType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 &&
            bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A &&
            bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return "image/png";
        }

        if (bytes.Length >= 12 &&
            bytes[0] == 0x52 && bytes[1] == 0x49 &&
            bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 &&
            bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return "image/webp";
        }

        return null;
    }
}

public sealed class PiecePageAnalysisValidationException : Exception
{
    public PiecePageAnalysisValidationException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed class PiecePageAnalysisProviderException : Exception
{
    public PiecePageAnalysisProviderException(
        string code,
        string message,
        int? providerStatusCode = null)
        : base(message)
    {
        Code = code;
        ProviderStatusCode = providerStatusCode;
    }

    public string Code { get; }
    public int? ProviderStatusCode { get; }
}

public sealed class GeminiPiecePageImageProvider : IPiecePageImageProvider
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly Microsoft.Extensions.Options.IOptions<GeminiPieceAnalysisOptions> _options;
    private readonly IGeminiApiKeyStore _keyStore;

    public GeminiPiecePageImageProvider(
        IHttpClientFactory httpClientFactory,
        Microsoft.Extensions.Options.IOptions<GeminiPieceAnalysisOptions> options,
        IGeminiApiKeyStore keyStore)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _keyStore = keyStore;
    }

    public async Task<PiecePageAnalysisResponse> AnalyzeAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken cancellationToken)
    {
        var options = _options.Value;
        var apiKey = await _keyStore.GetAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new PiecePageAnalysisProviderException(
                "GEMINI_API_KEY_REQUIRED",
                "GEMINI_API_KEY_REQUIRED");
        }

        var model = await ResolveModelAsync(options, apiKey, cancellationToken);

        using var imageBuffer = new MemoryStream();
        await imageStream.CopyToAsync(imageBuffer, cancellationToken);
        if (imageBuffer.Length == 0)
        {
            throw new PiecePageAnalysisValidationException("invalid-image", "الصورة فارغة.");
        }

        var payload = new
        {
            systemInstruction = new
            {
                parts = new[]
                {
                    new
                    {
                        text = "You extract only customer piece names and their corresponding page numbers from handwritten Arabic notebook pages. Ignore check marks, row-order numbers, totals, side notes, headings, and every data field except name and pageNumber. Do not assume a fixed row count. Return only rows that are actually present. If a name or page number is unclear or missing, keep the row and set status to uncertain. Use review for moderate uncertainty. Use clear only when both fields are readable with high confidence. Never invent missing text. Do not infer page numbers from row order. The JSON response must follow the provided schema exactly."
                    }
                }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new
                        {
                            text = "Read this notebook page and return only name and pageNumber fields for the actual rows. Ignore check marks and all unrelated numbers or text."
                        },
                        new
                        {
                            inline_data = new
                            {
                                mime_type = mimeType,
                                data = Convert.ToBase64String(imageBuffer.ToArray())
                            }
                        }
                    }
                }
            },
            generationConfig = new
            {
                responseMimeType = "application/json",
                responseSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        rows = new
                        {
                            type = "array",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    rowOrder = new { type = "integer" },
                                    name = new { type = "string" },
                                    pageNumber = new { type = "string" },
                                    status = new
                                    {
                                        type = "string",
                                        @enum = new[] { "clear", "review", "uncertain" }
                                    }
                                },
                                required = new[] { "rowOrder", "name", "pageNumber", "status" }
                            }
                        }
                    },
                    required = new[] { "rows" }
                }
            }
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{options.BaseUrl.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");
        request.Headers.Add("x-goog-api-key", apiKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload),
            Encoding.UTF8,
            "application/json");

        using var client = _httpClientFactory.CreateClient("YasinWorkshop.Gemini");

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PiecePageAnalysisProviderException("provider-timeout", "انتهت مهلة تحليل الصورة.", 504);
        }
        catch (HttpRequestException)
        {
            throw new PiecePageAnalysisProviderException(
                "provider-network",
                "تعذر الوصول إلى خدمة Gemini عبر الشبكة.",
                null);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
                throw ClassifyGeminiError(response.StatusCode, responseBody);
            }

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseGeminiResponse(responseJson);
        }
    }

    public static PiecePageAnalysisProviderException ClassifyGeminiError(
        System.Net.HttpStatusCode statusCode,
        string? responseBody)
    {
        var lowerBody = responseBody?.ToLowerInvariant() ?? string.Empty;
        var status = (int)statusCode;

        if ((statusCode is System.Net.HttpStatusCode.BadRequest
            or System.Net.HttpStatusCode.Unauthorized
            or System.Net.HttpStatusCode.Forbidden) &&
            (lowerBody.Contains("api key") ||
             lowerBody.Contains("api_key") ||
             lowerBody.Contains("apikey") ||
             lowerBody.Contains("permission denied") ||
             lowerBody.Contains("unauthenticated") ||
             lowerBody.Contains("invalid authentication") ||
             lowerBody.Contains("api_key_invalid") ||
             lowerBody.Contains("api_key_invalid")))
        {
            return new PiecePageAnalysisProviderException(
                "provider-invalid-key",
                "مفتاح Gemini غير صالح أو غير مخول.",
                status);
        }

        if (statusCode == System.Net.HttpStatusCode.TooManyRequests ||
            lowerBody.Contains("resource_exhausted") ||
            lowerBody.Contains("quota") ||
            lowerBody.Contains("free tier") ||
            lowerBody.Contains("rate limit") ||
            lowerBody.Contains("too many requests"))
        {
            return new PiecePageAnalysisProviderException(
                "provider-quota",
                "تم تجاوز حد Gemini أو حصة Free Tier.",
                status);
        }

        if (statusCode == System.Net.HttpStatusCode.NotFound ||
            (lowerBody.Contains("not found") &&
             (lowerBody.Contains("model") || lowerBody.Contains("generatecontent"))) ||
            lowerBody.Contains("model not found") ||
            lowerBody.Contains("model_not_found"))
        {
            return new PiecePageAnalysisProviderException(
                "provider-model-unavailable",
                "نموذج Gemini غير متاح حاليًا.",
                status);
        }

        if (statusCode is System.Net.HttpStatusCode.BadRequest
            or System.Net.HttpStatusCode.UnprocessableEntity)
        {
            if (lowerBody.Contains("response_schema") ||
                lowerBody.Contains("response_mime_type") ||
                lowerBody.Contains("response mime") ||
                lowerBody.Contains("structured output") ||
                lowerBody.Contains("json schema") ||
                lowerBody.Contains("schema") && lowerBody.Contains("support"))
            {
                return new PiecePageAnalysisProviderException(
                    "provider-schema-unsupported",
                    "النموذج لا يدعم Structured Output للصورة حاليًا.",
                    status);
            }

            if (lowerBody.Contains("inline_data") ||
                lowerBody.Contains("image input") ||
                lowerBody.Contains("image data") ||
                lowerBody.Contains("mime type") ||
                lowerBody.Contains("payload") ||
                lowerBody.Contains("invalid image"))
            {
                return new PiecePageAnalysisProviderException(
                    "provider-payload-invalid",
                    "تعذر إرسال صورة التحليل إلى Gemini بصورة صالحة.",
                    status);
            }

            return new PiecePageAnalysisProviderException(
                "provider-payload-invalid",
                "طلب التحليل إلى Gemini غير صالح.",
                status);
        }

        if (statusCode == (System.Net.HttpStatusCode)413)
        {
            return new PiecePageAnalysisProviderException(
                "provider-payload-invalid",
                "حجم صورة التحليل كبير جدًا.",
                status);
        }

        if (statusCode is System.Net.HttpStatusCode.RequestTimeout
            or System.Net.HttpStatusCode.GatewayTimeout)
        {
            return new PiecePageAnalysisProviderException(
                "provider-timeout",
                "استغرق تحليل Gemini وقتًا أطول من المتوقع.",
                status);
        }

        if (statusCode is System.Net.HttpStatusCode.BadGateway
            or System.Net.HttpStatusCode.ServiceUnavailable)
        {
            return new PiecePageAnalysisProviderException(
                "provider-network",
                "تعذر الوصول إلى خدمة Gemini عبر الشبكة.",
                status);
        }

        return new PiecePageAnalysisProviderException(
            "provider-error",
            "فشل مزود Gemini دون تفاصيل آمنة إضافية.",
            status);
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken)
    {
        var options = _options.Value;
        var apiKey = await _keyStore.GetAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new PiecePageAnalysisProviderException(
                "GEMINI_API_KEY_REQUIRED",
                "GEMINI_API_KEY_REQUIRED");
        }

        var model = await ResolveModelAsync(options, apiKey, cancellationToken);
        var payload = new
        {
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[]
                    {
                        new { text = "Reply exactly: OK" }
                    }
                }
            },
            generationConfig = new
            {
                maxOutputTokens = 1
            }
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{options.BaseUrl.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");
        request.Headers.Add("x-goog-api-key", apiKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload),
            Encoding.UTF8,
            "application/json");

        using var client = _httpClientFactory.CreateClient("YasinWorkshop.Gemini");
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PiecePageAnalysisProviderException("provider-timeout", "انتهت مهلة تحليل Gemini.", 504);
        }
        catch (HttpRequestException)
        {
            throw new PiecePageAnalysisProviderException("provider-network", "تعذر الوصول إلى خدمة Gemini عبر الشبكة.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
                throw ClassifyGeminiError(response.StatusCode, responseBody);
            }
        }
    }

    private async Task<string> ResolveModelAsync(
        GeminiPieceAnalysisOptions options,
        string apiKey,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{options.BaseUrl.TrimEnd('/')}/v1beta/models");
        request.Headers.Add("x-goog-api-key", apiKey);

        using var client = _httpClientFactory.CreateClient("YasinWorkshop.Gemini");
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PiecePageAnalysisProviderException("provider-timeout", "انتهت مهلة الاتصال بـGemini.", 504);
        }
        catch (HttpRequestException)
        {
            throw new PiecePageAnalysisProviderException("provider-network", "تعذر الوصول إلى خدمة Gemini عبر الشبكة.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
                throw ClassifyGeminiError(response.StatusCode, responseBody);
            }

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(responseJson);
            if (!document.RootElement.TryGetProperty("models", out var models) ||
                models.ValueKind != JsonValueKind.Array)
            {
                throw new PiecePageAnalysisProviderException(
                    "provider-model-unavailable",
                    "تعذر اختيار نموذج Gemini متاح حاليًا.");
            }

            var available = new List<(string Name, bool SupportsGenerateContent)>();
            foreach (var model in models.EnumerateArray())
            {
                if (!model.TryGetProperty("name", out var nameElement) ||
                    nameElement.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var name = nameElement.GetString()?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var supportsGenerate = false;
                if (model.TryGetProperty("supportedGenerationMethods", out var methods) &&
                    methods.ValueKind == JsonValueKind.Array)
                {
                    supportsGenerate = methods.EnumerateArray().Any(method =>
                        method.ValueKind == JsonValueKind.String &&
                        string.Equals(method.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase));
                }

                available.Add((name, supportsGenerate));
            }

            var usable = available
                .Where(model => model.SupportsGenerateContent &&
                                model.Name.Contains("gemini", StringComparison.OrdinalIgnoreCase))
                .Select(model => model.Name)
                .ToList();

            if (usable.Count == 0)
            {
                throw new PiecePageAnalysisProviderException(
                    "provider-model-unavailable",
                    "لا يوجد نموذج Gemini يدعم إدخال الصور حاليًا.");
            }

            var selected = SelectGenerateContentModel(usable);
            if (string.IsNullOrWhiteSpace(selected))
            {
                throw new PiecePageAnalysisProviderException(
                    "provider-model-unavailable",
                    "لا يوجد نموذج Gemini متاح لإطار التحليل حاليًا.");
            }

            var slashIndex = selected.LastIndexOf('/');
            return slashIndex >= 0 ? selected[(slashIndex + 1)..] : selected;
        }
    }

    public static string? SelectGenerateContentModel(
        IEnumerable<string> availableModels)
    {
        var names = availableModels
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .ToList();

        var selected = names.FirstOrDefault(name =>
            name.EndsWith("/gemini-3.8-flash", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "gemini-3.8-flash", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(selected))
        {
            var slashIndex = selected.LastIndexOf('/');
            return slashIndex >= 0 ? selected[(slashIndex + 1)..] : selected;
        }

        selected = names.FirstOrDefault(name =>
            name.EndsWith("/gemini-3.5-flash-lite", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "gemini-3.5-flash-lite", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(selected))
        {
            var slashIndex = selected.LastIndexOf('/');
            return slashIndex >= 0 ? selected[(slashIndex + 1)..] : selected;
        }

        return null;
    }

    public static PiecePageAnalysisResponse ParseGeminiResponse(string responseJson)
    {
        if (string.IsNullOrWhiteSpace(responseJson))
        {
            throw new PiecePageAnalysisProviderException("invalid-provider-json", "استجابة Gemini غير صالحة.");
        }

        using var document = JsonDocument.Parse(responseJson);
        var root = document.RootElement;

        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            throw new PiecePageAnalysisProviderException("invalid-provider-json", "لا توجد نتيجة قابلة للاستخدام من Gemini.");
        }

        var candidate = candidates[0];
        if (!candidate.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
        {
            throw new PiecePageAnalysisProviderException("invalid-provider-json", "صيغة Gemini غير صالحة.");
        }

        var structuredText = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                structuredText.Append(text.GetString());
            }
        }

        var textJson = structuredText.ToString().Trim();
        if (textJson.StartsWith("```", StringComparison.Ordinal))
        {
            var firstLineEnd = textJson.IndexOf('\n');
            if (firstLineEnd >= 0)
            {
                textJson = textJson[(firstLineEnd + 1)..].Trim();
            }

            if (textJson.EndsWith("```", StringComparison.Ordinal))
            {
                textJson = textJson[..^3].Trim();
            }
        }

        if (textJson.Length == 0)
        {
            throw new PiecePageAnalysisProviderException("invalid-provider-json", "Gemini لم يرجع JSON صالحًا.");
        }

        JsonDocument structuredDocument;
        try
        {
            structuredDocument = JsonDocument.Parse(textJson);
        }
        catch (JsonException)
        {
            throw new PiecePageAnalysisProviderException("invalid-provider-json", "Gemini لم يرجع JSON صالحًا.");
        }

        using (structuredDocument)
        {
            var structuredRoot = structuredDocument.RootElement;
            if (!structuredRoot.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array)
            {
                throw new PiecePageAnalysisProviderException("invalid-provider-json", "نتيجة Gemini لا تحتوي صفوفًا منظمة.");
            }

            var normalized = new List<PiecePageAnalysisRow>();
            var rowIndex = 1;

            foreach (var row in rows.EnumerateArray())
            {
                var rowOrder = rowIndex;
                if (row.TryGetProperty("rowOrder", out var rowOrderElement) &&
                    rowOrderElement.ValueKind == JsonValueKind.Number &&
                    rowOrderElement.TryGetInt32(out var parsedRowOrder) &&
                    parsedRowOrder > 0)
                {
                    rowOrder = parsedRowOrder;
                }

                var name = ReadJsonString(row, "name");
                var pageNumber = ReadJsonString(row, "pageNumber");
                var status = ReadJsonString(row, "status").ToLowerInvariant();

                if (status is not "clear" and not "review" and not "uncertain")
                {
                    status = "uncertain";
                }

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(pageNumber))
                {
                    status = "uncertain";
                }

                normalized.Add(new PiecePageAnalysisRow(
                    rowOrder,
                    name,
                    pageNumber,
                    status));
                rowIndex++;
            }

            return new PiecePageAnalysisResponse(normalized);
        }
    }

    private static string ReadJsonString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
    }
}

public sealed class FakePiecePageImageProvider : IPiecePageImageProvider
{
    private readonly PiecePageAnalysisResponse _response;

    public FakePiecePageImageProvider(PiecePageAnalysisResponse response)
    {
        _response = response;
    }

    public Task<PiecePageAnalysisResponse> AnalyzeAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(_response);
    }

    public Task TestConnectionAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
