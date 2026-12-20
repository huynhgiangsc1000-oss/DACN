using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AidFlow.Web.Services.Interfaces;

namespace AidFlow.Web.Services.Implementations;

public class AiAdvisoryService : IAiAdvisoryService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public AiAdvisoryService(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task<AiAnalysisResult> AnalyzeAsync(
        AiAnalysisInput input,
        CancellationToken cancellationToken = default)
    {
        var apiKey = _configuration["Ai:ApiKey"];
        var model = _configuration["Ai:Model"];

        if (!string.IsNullOrWhiteSpace(apiKey) && !string.IsNullOrWhiteSpace(model))
        {
            try
            {
                var externalJson = await CallExternalAiAsync(apiKey, model, input, cancellationToken);
                if (!string.IsNullOrWhiteSpace(externalJson))
                {
                    return new AiAnalysisResult(externalJson, 0.9000m);
                }
            }
            catch (HttpRequestException)
            {
                // Fallback sang bộ phân tích nội bộ nếu dịch vụ AI ngoài tạm thời không khả dụng
            }
            catch (JsonException)
            {
                // Fallback sang bộ phân tích nội bộ nếu phản hồi ngoài không đúng JSON
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Timeout -> fallback sang bộ phân tích nội bộ
            }
        }

        return BuildLocalAnalysis(input);
    }

    private async Task<string?> CallExternalAiAsync(
        string apiKey,
        string model,
        AiAnalysisInput input,
        CancellationToken cancellationToken)
    {
        var endpoint = _configuration["Ai:Endpoint"] ?? "https://api.openai.com/v1/chat/completions";
        var stockSummary = string.Join("; ", input.WarehouseStocks.Select(s =>
            $"{s.ItemName}: khả dụng {s.TotalAvailable} {s.Unit}, dự trữ phòng thiếu {s.TotalSafetyReserve} {s.Unit}, ngưỡng tối thiểu {s.MinStockAlert}"));
        var requestedSummary = string.Join("; ", input.RequestedItems.Select(i =>
            $"{i.ItemName}: yêu cầu {i.RequestedQty} {i.Unit}, xác minh {i.VerifiedQty?.ToString() ?? "chưa"}"));

        var prompt =
            $"Loại phân tích: {input.AdvisoryType}.\n" +
            $"Mã yêu cầu: {input.RequestCode}. Khu vực: {input.AreaName}. Loại thiên tai: {input.DisasterType}.\n" +
            $"Số người bị ảnh hưởng: {input.AffectedPeopleCount}. Mức ưu tiên hiện tại: {input.CurrentUrgencyLevel}/4.\n" +
            $"Mô tả thiệt hại: {input.SanitizedDescription}\n" +
            $"Nhu cầu đề xuất: {requestedSummary}\n" +
            $"Tồn kho hiện tại: {stockSummary}\n" +
            "Hãy trả về DUY NHẤT một JSON object hợp lệ với các trường: " +
            "dangerLevel (1-4), dangerLabel, riskScore (0-100), urgencyLevel (1-4), suggestion, rationale, safetyReserveAdvice, " +
            "requiredEquipment (mảng gồm: name, category, priority, recommendedQty, unit, inStockQty, safetyReserveQty, shortageQty, status, reason).";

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
                    content = "Bạn là trợ lý phân tích cứu trợ thiên tai AidFlow (QĐ13: chỉ đưa khuyến nghị tham khảo, con người quyết định). Trả lời ngắn gọn bằng tiếng Việt dưới dạng JSON thuần túy, không bọc markdown."
                },
                new
                {
                    role = "user",
                    content = prompt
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
            return null;
        }

        var cleaned = StripMarkdownJsonFence(content);
        using var parsed = JsonDocument.Parse(cleaned);
        var root = parsed.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(cleaned, JsonOptions)
            ?? new Dictionary<string, object?>();
        dict["source"] = $"External AI ({model})";
        return JsonSerializer.Serialize(dict, JsonOptions);
    }

    private static string StripMarkdownJsonFence(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = trimmed.IndexOf('\n');
            if (firstNewLine >= 0)
            {
                trimmed = trimmed[(firstNewLine + 1)..];
            }
            if (trimmed.EndsWith("```", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^3];
            }
        }
        return trimmed.Trim();
    }

    private static AiAnalysisResult BuildLocalAnalysis(AiAnalysisInput input)
    {
        var disasterNorm = NormalizeText(input.DisasterType);
        var descNorm = NormalizeText(input.SanitizedDescription);
        var combinedNorm = $"{disasterNorm} {descNorm}";

        var score = 20;
        var reasons = new List<string>();

        if (ContainsAny(combinedNorm, "bao", "lu", "ngap", "lu quet", "sat lo", "dong dat", "chay", "hoa hoan"))
        {
            score += 20;
            reasons.Add($"Loại sự cố '{input.DisasterType}' có nguy cơ lan rộng và ảnh hưởng an toàn tính mạng");
        }
        else
        {
            score += 10;
            reasons.Add($"Sự cố '{input.DisasterType}' cần theo dõi chặt chẽ diễn biến hiện trường");
        }

        var criticalKeywords = new[]
        {
            ("co lap", 18, "khu vực bị cô lập"),
            ("chia cat", 15, "giao thông bị chia cắt"),
            ("ngap sau", 18, "ngập sâu"),
            ("lu quet", 20, "nguy cơ lũ quét"),
            ("vui lap", 22, "nguy cơ vùi lấp"),
            ("sap", 16, "sập/hư hại công trình"),
            ("bi thuong", 18, "có người bị thương"),
            ("nguoi gia", 10, "có người cao tuổi"),
            ("tre em", 10, "có trẻ em"),
            ("mat dien", 8, "mất điện diện rộng"),
            ("thieu nuoc", 12, "thiếu nước sạch"),
            ("khan cap", 12, "tính chất khẩn cấp"),
            ("khoi doc", 18, "nhiều khói độc nguy hiểm"),
            ("chay lon", 20, "đám cháy lớn lan nhanh"),
            ("bi bong", 18, "có nạn nhân bị bỏng"),
            ("ngat khoi", 18, "có nguy cơ ngạt khói"),
            ("mac ket", 18, "có người bị mắc kẹt")
        };

        var matchedSignals = new List<string>();
        foreach (var (kw, weight, label) in criticalKeywords)
        {
            if (combinedNorm.Contains(kw, StringComparison.Ordinal))
            {
                score += weight;
                matchedSignals.Add(label);
            }
        }
        if (matchedSignals.Count > 0)
        {
            reasons.Add("Phát hiện dấu hiệu rủi ro cao: " + string.Join(", ", matchedSignals));
        }

        if (input.AffectedPeopleCount >= 200)
        {
            score += 22;
            reasons.Add($"Quy mô ảnh hưởng rất lớn ({input.AffectedPeopleCount} người)");
        }
        else if (input.AffectedPeopleCount >= 50)
        {
            score += 14;
            reasons.Add($"Quy mô ảnh hưởng lớn ({input.AffectedPeopleCount} người)");
        }
        else if (input.AffectedPeopleCount >= 15)
        {
            score += 8;
            reasons.Add($"Số người cần hỗ trợ ({input.AffectedPeopleCount} người)");
        }

        var isUnspecifiedSos = ContainsAny(disasterNorm, "chua ro") || ContainsAny(descNorm, "chua co mo ta");
        if (isUnspecifiedSos)
        {
            score = Math.Max(score, 68);
            reasons.Add("Tín hiệu SOS 1 chạm chưa có mô tả hiện trường — tự động giữ chỗ gói sơ ứng đa năng và yêu cầu tổng đài gọi lại xác minh");
        }

        var isPeopleUnknown = ContainsAny(descNorm, "chua ro so nguoi");
        if (isPeopleUnknown)
        {
            reasons.Add("Chưa xác định số người bị ảnh hưởng — chỉ giữ chỗ gói sơ ứng tối thiểu cho 1 hộ (~5 người) để tránh lãng phí tồn kho, cần gọi lại xác minh số người thực tế");
        }

        score = Math.Clamp(Math.Max(score, input.CurrentUrgencyLevel * 20), 15, 98);

        var dangerLevel = score switch
        {
            >= 80 => 4,
            >= 60 => 3,
            >= 35 => 2,
            _ => 1
        };

        var dangerLabel = dangerLevel switch
        {
            4 => "Khẩn cấp",
            3 => "Cao",
            2 => "Trung bình",
            _ => "Thấp"
        };

        var equipment = BuildEquipmentRecommendations(disasterNorm, descNorm, input.AffectedPeopleCount, dangerLevel, input.WarehouseStocks);

        var needSafetyReserveItems = equipment
            .Where(e => e.Status.Contains("dự trữ", StringComparison.OrdinalIgnoreCase) || e.ShortageQty > 0)
            .Select(e => $"{e.Name} (thiếu/cần bổ sung {e.ShortageQty} {e.Unit}, dự trữ kho: {e.SafetyReserveQty})")
            .ToList();

        var safetyReserveAdvice = needSafetyReserveItems.Count > 0
            ? "Cảnh báo thiếu hàng khả dụng cho: " + string.Join("; ", needSafetyReserveItems)
                + ". Đề xuất thủ kho vào Kiểm kê / Dự trữ để huy động phần Dự trữ phòng thiếu hoặc nhập bổ sung gấp."
            : "Tồn kho khả dụng hiện đáp ứng được nhu cầu cơ bản; tiếp tục giữ nguyên phần Dự trữ phòng thiếu để phòng tình huống phát sinh.";

        var suggestion = input.AdvisoryType switch
        {
            "CLASSIFY" => $"Phân loại sự cố: {input.DisasterType} — Mức nguy hiểm {dangerLabel} ({dangerLevel}/4, điểm rủi ro {score}/100).",
            "SUMMARIZE" => $"Tóm tắt {input.RequestCode}: {input.DisasterType} tại {input.AreaName} ảnh hưởng {input.AffectedPeopleCount} người. Mức nguy hiểm {dangerLabel} ({score}/100). Cần ưu tiên {string.Join(", ", equipment.Take(3).Select(e => $"{e.RecommendedQty} {e.Unit} {e.Name}"))}.",
            "PRIORITY" => $"Đề xuất đặt mức ưu tiên {dangerLevel}/4 ({dangerLabel}) cho yêu cầu {input.RequestCode} với điểm rủi ro {score}/100.",
            "DUPLICATE_CHECK" => input.IsPotentialDuplicate || input.SimilarRecentCount > 0
                ? $"Phát hiện {Math.Max(1, input.SimilarRecentCount)} yêu cầu tương tự gần đây cùng khu vực hoặc số điện thoại. Cần xác minh đối chiếu trước khi duyệt."
                : "Không phát hiện yêu cầu trùng lặp gần đây cùng khu vực hoặc số điện thoại.",
            "ALLOCATION" => $"Đề xuất phân bổ ưu tiên FEFO cho {input.RequestCode}: đối chiếu {equipment.Count(e => e.InStockQty > 0)} nhóm hàng có sẵn trong kho và theo dõi dự trữ phòng thiếu.",
            _ => $"Đánh giá mức độ nguy hiểm: {dangerLabel} (Mức {dangerLevel}/4 · Điểm rủi ro {score}/100). Đề xuất chuẩn bị {equipment.Count} loại thiết bị và nhu yếu phẩm thiết yếu cho {input.AffectedPeopleCount} người."
        };

        var payload = new
        {
            source = "AidFlow AI Engine (Nội bộ)",
            advisoryType = input.AdvisoryType,
            dangerLevel,
            dangerLabel,
            riskScore = score,
            urgencyLevel = dangerLevel,
            suggestion,
            rationale = string.Join(". ", reasons) + ".",
            safetyReserveAdvice,
            requiredEquipment = equipment.Select(e => new
            {
                supplyItemId = e.SupplyItemId,
                name = e.Name,
                category = e.Category,
                priority = e.Priority,
                recommendedQty = e.RecommendedQty,
                unit = e.Unit,
                inStockQty = e.InStockQty,
                safetyReserveQty = e.SafetyReserveQty,
                shortageQty = e.ShortageQty,
                status = e.Status,
                reason = e.Reason
            })
        };

        var confidence = input.SanitizedDescription.Length >= 30 ? 0.8600m : 0.7400m;
        return new AiAnalysisResult(JsonSerializer.Serialize(payload, JsonOptions), confidence);
    }

    private sealed record EquipmentRec(
        int? SupplyItemId,
        string Name,
        string Category,
        string Priority,
        int RecommendedQty,
        string Unit,
        int InStockQty,
        int SafetyReserveQty,
        int ShortageQty,
        string Status,
        string Reason);

    private static List<EquipmentRec> BuildEquipmentRecommendations(
        string disasterNorm,
        string descNorm,
        int peopleCount,
        int dangerLevel,
        IReadOnlyList<AiStockSnapshotItem> stocks)
    {
        var specs = new List<(string Name, string Category, string Priority, int Qty, string Unit, string Reason, string[] MatchKeywords)>();

        // Ưu tiên phân loại theo Loại thiên tai (DisasterType) người dùng/tổng đài chọn;
        // chỉ suy luận từ mô tả nếu DisasterType không chỉ rõ loại sự cố.
        var isUnspecified = ContainsAny(disasterNorm, "chua ro");
        var explicitFire = !isUnspecified && ContainsAny(disasterNorm, "hoa hoan", "chay", "pccc", "no");
        var explicitLandslide = !isUnspecified && ContainsAny(disasterNorm, "sat lo", "dong dat", "vui lap", "sap");
        var explicitMedical = !isUnspecified && ContainsAny(disasterNorm, "y te", "cap cuu", "bi thuong", "dich benh", "tai nan");
        var explicitFlood = !isUnspecified && ContainsAny(disasterNorm, "bao", "lu", "ngap", "trieu cuong");
        var hasExplicitCategory = isUnspecified || explicitFire || explicitLandslide || explicitMedical || explicitFlood;

        var isFire = !isUnspecified && (explicitFire || (!hasExplicitCategory && ContainsAny(descNorm, "hoa hoan", "dam chay", "chay lon", "khoi doc", "bi bong", "ngat khoi")));
        var isLandslideOrQuake = !isUnspecified && (explicitLandslide || (!hasExplicitCategory && ContainsAny(descNorm, "sat lo", "dong dat", "vui lap", "sap nha")));
        var isMedical = !isUnspecified && (explicitMedical || (!hasExplicitCategory && ContainsAny(descNorm, "cap cuu", "bi thuong", "ngat xiu", "tai nan", "benh nhan")));
        var isFloodOrStorm = !isUnspecified && (explicitFlood || (!hasExplicitCategory && !isFire && !isLandslideOrQuake && !isMedical
            && ContainsAny(descNorm, "bao", "lu quet", "nuoc lu", "ngap sau", "ngap lut")));

        if (isFire)
        {
            specs.Add(("Mặt nạ phòng độc / Lọc khói", "Thiết bị bảo hộ PCCC", "Khẩn cấp",
                Math.Max(10, peopleCount), "Chiếc",
                "Bảo vệ hô hấp cho người dân và lực lượng ứng cứu trong đám cháy", new[] { "ITEM-MATNA-01", "mat na", "loc khoi" }));
            specs.Add(("Bình chữa cháy & Dụng cụ phá dỡ", "Thiết bị PCCC", "Khẩn cấp",
                Math.Max(4, (int)Math.Ceiling(peopleCount / 12.0)), "Bộ",
                "Khống chế đám cháy lan và phá cửa mở lối thoát hiểm", new[] { "ITEM-PCCC-01", "binh chua chay", "pha do" }));
            specs.Add(("Chăn chống cháy & Bộ sơ cứu bỏng", "Y tế PCCC", "Khẩn cấp",
                Math.Max(4, (int)Math.Ceiling(peopleCount / 8.0)), "Bộ",
                "Dập lửa bám quần áo, bảo vệ người thoát nạn và sơ cứu bỏng khẩn cấp", new[] { "ITEM-BONG-01", "chan chong chay", "so cuu bong" }));
            specs.Add(("Bình oxy y tế mini & Bông băng cầm máu", "Y tế khẩn cấp", "Cao",
                Math.Max(3, (int)Math.Ceiling(peopleCount / 10.0)), "Bộ",
                "Hỗ trợ nạn nhân ngạt khói và vết thương khi sơ tán", new[] { "ITEM-OXY-01", "oxy y te", "cam mau" }));
            specs.Add(("Bộ sơ cứu y tế cơ bản", "Y tế", "Khẩn cấp",
                Math.Max(2, (int)Math.Ceiling(peopleCount / 10.0)), "Bộ",
                "Sơ cứu vết thương, sát khuẩn tại hiện trường hỏa hoạn", new[] { "ITEM-YTE-01", "so cuu" }));
            specs.Add(("Nước suối đóng chai 500ml", "Nước uống", "Cao",
                Math.Max(4, (int)Math.Ceiling(peopleCount / 5.0)), "Thùng",
                "Bù nước và hỗ trợ làm mát, rửa khói bụi cho nạn nhân", new[] { "ITEM-NUOC-01", "nuoc suoi" }));
        }
        else if (isFloodOrStorm)
        {
            specs.Add(("Áo phao cứu sinh", "Thiết bị cứu hộ", "Khẩn cấp",
                Math.Max(10, peopleCount), "Chiếc",
                "Bảo đảm an toàn cho người dân vùng ngập sâu và đội tiếp cận", new[] { "ITEM-AP-01", "ao phao" }));
            specs.Add(("Xuồng cứu hộ / Phao bè", "Thiết bị cứu hộ", "Khẩn cấp",
                Math.Max(1, (int)Math.Ceiling(peopleCount / 40.0)), "Bộ",
                "Di chuyển sơ tán và tiếp tế tại khu vực bị nước lũ chia cắt", new[] { "ITEM-XUONG-01", "xuong cuu ho", "phao be" }));
            specs.Add(("Đèn pin chống nước & Pin dự phòng", "Thiết bị chiếu sáng", "Cao",
                Math.Max(5, (int)Math.Ceiling(peopleCount / 8.0)), "Bộ",
                "Phục vụ tìm kiếm cứu nạn ban đêm khi mất điện lưới", new[] { "ITEM-DENPIN-01", "den pin" }));
            specs.Add(("Bộ sơ cứu y tế cơ bản", "Y tế", dangerLevel >= 3 ? "Khẩn cấp" : "Cao",
                Math.Max(2, (int)Math.Ceiling(peopleCount / 10.0)), "Bộ",
                "Sơ cứu vết thương, sát khuẩn và phòng dịch sau thiên tai", new[] { "ITEM-YTE-01", "so cuu" }));
            specs.Add(("Nước suối đóng chai 500ml", "Nước uống", "Khẩn cấp",
                Math.Max(5, (int)Math.Ceiling(peopleCount / 3.0)), "Thùng",
                "Đảm bảo nước uống sạch tối thiểu trong 48-72 giờ đầu", new[] { "ITEM-NUOC-01", "nuoc suoi" }));
            specs.Add(("Mì gói ăn liền", "Lương thực", "Cao",
                Math.Max(5, (int)Math.Ceiling(peopleCount / 4.0)), "Thùng",
                "Lương thực sử dụng nhanh khi chưa có điều kiện nấu nướng", new[] { "ITEM-MI-01", "mi goi" }));
            specs.Add(("Gạo tẻ đóng bao 10kg", "Lương thực", "Trung bình",
                Math.Max(3, (int)Math.Ceiling(peopleCount / 8.0)), "Bao",
                "Đảm bảo lương thực ổn định cho các hộ dân sau sơ tán", new[] { "ITEM-GAO-01", "gao te" }));
        }
        else if (isLandslideOrQuake)
        {
            specs.Add(("Bộ dụng cụ cứu nạn (xẻng, xà beng, dây thừng)", "Thiết bị cứu hộ", "Khẩn cấp",
                Math.Max(2, (int)Math.Ceiling(peopleCount / 20.0)), "Bộ",
                "Khơi thông tuyến đường bị sạt lở và giải cứu nạn nhân", new[] { "ITEM_BODUNGCU", "dung cu cu" }));
            specs.Add(("Mũ bảo hộ & Găng tay cứu nạn", "Thiết bị bảo hộ", "Khẩn cấp",
                Math.Max(6, (int)Math.Ceiling(peopleCount / 5.0)), "Bộ",
                "Bảo vệ đầu và tay cho lực lượng cứu hộ, người dân vùng sạt lở", new[] { "ITEM-MU-01", "mu bao ho" }));
            specs.Add(("Bạt che / Lều bạt dã chiến", "Trú ẩn khẩn cấp", "Khẩn cấp",
                Math.Max(2, (int)Math.Ceiling(peopleCount / 10.0)), "Chiếc",
                "Bố trí nơi ở tạm an toàn ngoài khu vực có nguy cơ sạt lở", new[] { "ITEM_BATCHE", "bat che" }));
            specs.Add(("Đèn pin chống nước & Pin dự phòng", "Thiết bị chiếu sáng", "Cao",
                Math.Max(4, (int)Math.Ceiling(peopleCount / 8.0)), "Bộ",
                "Chiếu sáng tìm kiếm cứu nạn trong đêm tại hiện trường sạt lở", new[] { "ITEM-DENPIN-01", "den pin" }));
            specs.Add(("Cáng cứu thương & Nẹp cố định", "Y tế chấn thương", "Khẩn cấp",
                Math.Max(2, (int)Math.Ceiling(peopleCount / 15.0)), "Bộ",
                "Cố định xương gãy và di chuyển nạn nhân bị vùi lấp", new[] { "ITEM-CANG-01", "cang cuu thuong" }));
            specs.Add(("Bộ sơ cứu y tế cơ bản", "Y tế", "Khẩn cấp",
                Math.Max(2, (int)Math.Ceiling(peopleCount / 10.0)), "Bộ",
                "Sơ cứu đa chấn thương tại chỗ", new[] { "ITEM-YTE-01", "so cuu" }));
            specs.Add(("Nước suối đóng chai 500ml", "Nước uống", "Khẩn cấp",
                Math.Max(5, (int)Math.Ceiling(peopleCount / 3.0)), "Thùng",
                "Cung cấp nước uống sạch cho khu sơ tán tạm thời", new[] { "ITEM-NUOC-01", "nuoc suoi" }));
            specs.Add(("Lương khô dinh dưỡng khẩn cấp", "Lương thực", "Cao",
                Math.Max(3, (int)Math.Ceiling(peopleCount / 8.0)), "Thùng",
                "Lương thực gọn nhẹ, dùng ngay không cần nấu khi bị chia cắt", new[] { "ITEM-LUONGKHO-01", "luong kho" }));
        }
        else if (isMedical)
        {
            specs.Add(("Cáng cứu thương & Nẹp cố định", "Y tế chấn thương", "Khẩn cấp",
                Math.Max(3, (int)Math.Ceiling(peopleCount / 12.0)), "Bộ",
                "Vận chuyển và cố định bệnh nhân nặng an toàn tới trạm y tế", new[] { "ITEM-CANG-01", "cang cuu thuong" }));
            specs.Add(("Bình oxy y tế mini & Bông băng cầm máu", "Y tế khẩn cấp", "Khẩn cấp",
                Math.Max(4, (int)Math.Ceiling(peopleCount / 8.0)), "Bộ",
                "Hỗ trợ hô hấp, cầm máu và cấp cứu nạn nhân nguy kịch", new[] { "ITEM-OXY-01", "oxy y te" }));
            specs.Add(("Bộ sơ cứu y tế cơ bản", "Y tế", "Khẩn cấp",
                Math.Max(4, (int)Math.Ceiling(peopleCount / 6.0)), "Bộ",
                "Sơ cứu vết thương, sát khuẩn và chăm sóc y tế ban đầu", new[] { "ITEM-YTE-01", "so cuu" }));
            specs.Add(("Nước suối đóng chai 500ml", "Nước uống", "Cao",
                Math.Max(3, (int)Math.Ceiling(peopleCount / 5.0)), "Thùng",
                "Phục vụ người bệnh và đội ngũ y tế hiện trường", new[] { "ITEM-NUOC-01", "nuoc suoi" }));
            specs.Add(("Lương khô dinh dưỡng khẩn cấp", "Lương thực", "Trung bình",
                Math.Max(2, (int)Math.Ceiling(peopleCount / 10.0)), "Thùng",
                "Bổ sung năng lượng nhanh cho nạn nhân và nhân viên y tế", new[] { "ITEM-LUONGKHO-01", "luong kho" }));
        }
        else
        {
            var compactUnknown = ContainsAny(descNorm, "chua ro so nguoi") && peopleCount <= 5;
            specs.Add(("Đèn pin chống nước & Pin dự phòng", "Thiết bị hỗ trợ", "Cao",
                compactUnknown ? 2 : Math.Max(4, (int)Math.Ceiling(peopleCount / 10.0)), "Bộ",
                "Hỗ trợ chiếu sáng và liên lạc hiện trường", new[] { "ITEM-DENPIN-01", "den pin" }));
            specs.Add(("Bộ sơ cứu y tế cơ bản", "Y tế", dangerLevel >= 3 ? "Khẩn cấp" : "Cao",
                compactUnknown ? 1 : Math.Max(2, (int)Math.Ceiling(peopleCount / 10.0)), "Bộ",
                "Sơ cứu vết thương và phòng dịch khẩn cấp", new[] { "ITEM-YTE-01", "so cuu" }));
            specs.Add(("Nước suối đóng chai 500ml", "Nước uống", "Khẩn cấp",
                compactUnknown ? 2 : Math.Max(5, (int)Math.Ceiling(peopleCount / 3.0)), "Thùng",
                "Đảm bảo nước uống sạch tối thiểu trong 48-72 giờ đầu", new[] { "ITEM-NUOC-01", "nuoc suoi" }));
            specs.Add(("Lương khô dinh dưỡng khẩn cấp", "Lương thực", "Cao",
                compactUnknown ? 1 : Math.Max(3, (int)Math.Ceiling(peopleCount / 8.0)), "Thùng",
                "Lương thực sử dụng ngay trong tình huống khẩn cấp", new[] { "ITEM-LUONGKHO-01", "luong kho" }));
            specs.Add(("Mì gói ăn liền", "Lương thực", "Trung bình",
                compactUnknown ? 2 : Math.Max(4, (int)Math.Ceiling(peopleCount / 6.0)), "Thùng",
                "Bổ sung nhu yếu phẩm thiết yếu", new[] { "ITEM-MI-01", "mi goi" }));
        }

        var result = new List<EquipmentRec>();
        foreach (var spec in specs)
        {
            var matched = spec.MatchKeywords.Length == 0
                ? null
                : stocks.FirstOrDefault(s =>
                {
                    var nameNorm = NormalizeText(s.ItemName);
                    var codeNorm = s.ItemCode.ToLowerInvariant();
                    return spec.MatchKeywords.Any(kw =>
                        nameNorm.Contains(kw, StringComparison.Ordinal)
                        || codeNorm.Contains(kw.ToLowerInvariant(), StringComparison.Ordinal));
                });

            if (matched is null)
            {
                result.Add(new EquipmentRec(
                    null,
                    spec.Name, spec.Category, spec.Priority, spec.Qty, spec.Unit,
                    0, 0, spec.Qty, "Thiết bị chuyên dụng ngoài danh mục kho", spec.Reason));
                continue;
            }

            var avail = matched.TotalAvailable;
            var reserve = matched.TotalSafetyReserve;
            var shortage = Math.Max(0, spec.Qty - avail);
            string status;
            if (avail >= spec.Qty)
            {
                status = "Đủ tồn khả dụng";
            }
            else if (avail + reserve >= spec.Qty)
            {
                status = "Cần huy động dự trữ phòng thiếu";
            }
            else
            {
                status = "Thiếu hàng - cần nhập gấp";
            }

            result.Add(new EquipmentRec(
                matched.SupplyItemId,
                matched.ItemName,
                spec.Category,
                spec.Priority,
                spec.Qty,
                matched.Unit,
                avail,
                reserve,
                shortage,
                status,
                spec.Reason));
        }

        return result;
    }

    private static bool ContainsAny(string text, params string[] keywords)
    {
        return keywords.Any(k => text.Contains(k, StringComparison.Ordinal));
    }

    private static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var normalized = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch == 'đ' ? 'd' : ch == 'Đ' ? 'd' : char.ToLowerInvariant(ch));
            }
        }
        return sb.ToString();
    }
}
