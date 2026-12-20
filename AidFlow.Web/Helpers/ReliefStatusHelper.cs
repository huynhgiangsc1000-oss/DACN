namespace AidFlow.Web.Helpers;

public static class ReliefStatusHelper
{
    public static (string Label, string BadgeClass) GetStatusDisplay(string status) => status switch
    {
        "DRAFT" => ("Nháp", "bg-secondary"),
        "PENDING_VERIFICATION" => ("Chờ xác minh", "bg-warning text-dark"),
        "NEED_MORE_INFO" => ("Cần bổ sung", "bg-info text-dark"),
        "VERIFIED" => ("Đã xác minh", "bg-primary"),
        "APPROVED" => ("Đã phê duyệt", "bg-success"),
        "REJECTED" => ("Từ chối", "bg-danger"),
        "ALLOCATED" => ("Đã phân bổ", "bg-indigo text-white"),
        "DELIVERING" => ("Đang vận chuyển", "bg-primary"),
        "PARTIAL_DELIVERED" => ("Giao một phần", "bg-warning text-dark"),
        "COMPLETED" => ("Hoàn thành", "bg-success"),
        "CANCELLED" => ("Đã hủy", "bg-dark"),
        _ => (status, "bg-secondary")
    };

    public static (string Label, string BadgeClass) GetUrgencyDisplay(byte urgency) => urgency switch
    {
        1 => ("Thấp (1)", "bg-secondary"),
        2 => ("Trung bình (2)", "bg-info text-dark"),
        3 => ("Cao (3)", "bg-warning text-dark"),
        4 => ("Khẩn cấp (4)", "bg-danger"),
        _ => ($"Mức {urgency}", "bg-secondary")
    };

    public static string GetVerificationResultLabel(string result) => result switch
    {
        "VALID" => "Hợp lệ",
        "INVALID" => "Không hợp lệ",
        "NEED_MORE_INFO" => "Cần bổ sung thông tin",
        _ => result
    };

    public static string GetApprovalDecisionLabel(string decision) => decision switch
    {
        "APPROVED" => "Phê duyệt",
        "REJECTED" => "Từ chối",
        "NEED_MORE_INFO" => "Yêu cầu bổ sung",
        _ => decision
    };

    public static (string Label, string BadgeClass) GetTransactionTypeDisplay(string type) => type switch
    {
        "IMPORT" => ("Nhập kho", "bg-success"),
        "EXPORT" => ("Xuất kho", "bg-primary"),
        "ADJUST" => ("Điều chỉnh kiểm kê", "bg-info text-dark"),
        "RESERVE" => ("Giữ chỗ phân bổ", "bg-warning text-dark"),
        "RELEASE_RESERVE" => ("Giải phóng giữ chỗ", "bg-secondary"),
        "MARK_DAMAGED" => ("Hàng hư hỏng", "bg-danger"),
        "MARK_EXPIRED" => ("Hàng hết hạn", "bg-dark"),
        "SAFETY_RESERVE" => ("Dự trữ phòng thiếu", "bg-indigo text-white"),
        _ => (type, "bg-secondary")
    };

    public static string GetAdvisoryTypeLabel(string type) => type switch
    {
        "DANGER_EQUIPMENT" => "Phân tích nguy hiểm & Thiết bị",
        "CLASSIFY" => "Phân loại",
        "SUMMARIZE" => "Tóm tắt",
        "PRIORITY" => "Gợi ý ưu tiên",
        "DUPLICATE_CHECK" => "Kiểm tra trùng",
        "ALLOCATION" => "Gợi ý phân bổ",
        _ => type
    };
}
