using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AidFlow.Web.Services.Interfaces;

namespace AidFlow.Web.Services.Implementations;

public class AiAdvisoryService : IAiAdvisoryService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public AiAdvisoryService(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task<string> GetAdviceAsync(
        string advisoryType,
        string requestContext,
        CancellationToken cancellationToken)
    {
        var apiKey = _configuration["Ai:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Chưa cấu hình Ai:ApiKey. Hãy lưu khóa bằng User Secrets hoặc biến môi trường.");
        }

        var endpoint = _configuration["Ai:Endpoint"] ?? "https://api.openai.com/v1/chat/completions";
        var model = _configuration["Ai:Model"];
        if (string.IsNullOrWhiteSpace(model))
        {
            throw new InvalidOperationException("Chưa cấu hình Ai:Model.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = JsonContent.Create(new
        {
            model,
            temperature = 0.2,
            messages = new[]
            {
                new
                {
                    role = "system",
                    content = "Bạn là trợ lý tham khảo cho điều phối cứu trợ. Không tự ra quyết định nghiệp vụ. Trả lời ngắn gọn bằng tiếng Việt, nêu rõ nội dung chỉ là khuyến nghị."
                },
                new
                {
                    role = "user",
                    content = $"Loại gợi ý: {advisoryType}. Chỉ sử dụng dữ liệu nghiệp vụ đã ẩn thông tin liên hệ sau đây:\n{requestContext}\nTrả kết quả dạng JSON hợp lệ với các trường suggestion, rationale, urgencyLevel (1-4 nếu phù hợp)."
                }
            }
        });

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Dịch vụ AI trả về HTTP {(int)response.StatusCode}.");
        }

        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var content = document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new JsonException("Dịch vụ AI không trả về nội dung gợi ý.");
        }

        return content;
    }
}
