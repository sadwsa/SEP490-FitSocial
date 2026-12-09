using Microsoft.AspNetCore.Components;

namespace FitSocial.Client.Layout;

/// <summary>
/// Logic xác định item đang active, dùng chung cho sidebar dọc (desktop/drawer)
/// và thanh điều hướng ngang dưới màn hình (mobile) để hai nơi luôn khớp nhau.
/// </summary>
public static class NavItemHelper
{
    public static bool IsActive(string name, NavigationManager navigation, string? activeItem = null)
    {
        if (!string.IsNullOrWhiteSpace(activeItem))
        {
            if (string.Equals(activeItem, name, StringComparison.OrdinalIgnoreCase))
                return true;

            if (name == "package-list" && string.Equals(activeItem, "packages", StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        // Đường dẫn hiện tại, tách query + path
        var relativePath = navigation.ToBaseRelativePath(navigation.Uri).ToLowerInvariant();
        var queryPart = relativePath.Contains('?') ? relativePath.Split('?', 2)[1].Split('#')[0] : string.Empty;
        bool isFromMyPackages = queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Any(q => q == "from=my-packages");
        var path = relativePath.Split('?')[0].Split('#')[0].Trim('/');
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var root = segments.Length > 0 ? segments[0] : string.Empty;

        // /cart, /checkout... nằm trong luồng mua hàng -> về Package List
        // LƯU Ý: /training-packages/purchased (My Purchased Packages) cố ý KHÔNG map
        // vào Package List – sidebar không có mục tương ứng nên không tô cam gì cả.
        bool isBuyingFlow = root == "cart" || root == "checkout";

        // Kiểm tra xem có đang xem chi tiết gói tập: /training-packages/{guid} hoặc /packages/{guid}
        bool isPackageDetail =
            (root == "training-packages" || root == "packages") &&
            segments.Length >= 2 &&
            Guid.TryParse(segments[1], out _);

        // /training-packages/... (dành cho Coach quản lý gói: /training-packages, /training-packages/edit/...)
        // Nếu đi từ My Packages (?from=my-packages) vào xem chi tiết gói thì vẫn giữ active ở My Packages.
        bool isCoachPackageFlow =
            root == "training-packages" &&
            (!isPackageDetail || isFromMyPackages) &&
            !segments.Contains("marketplace") &&
            !segments.Contains("purchased");

        // /workout-plan/... và /meal-plan/... là kế hoạch thuộc gói -> My Packages
        bool isPlanFlow = root == "workout-plan" || root == "meal-plan";

        return name switch
        {
            "home" => string.IsNullOrEmpty(root) || root == "home",

            "package-list" =>
                root == "packages" ||
                (root == "training-packages" && segments.Contains("marketplace")) ||
                (isPackageDetail && !isFromMyPackages) ||
                isBuyingFlow,

            "my-packages" => isCoachPackageFlow || isPlanFlow,

            "coaches" => root == "coaches",

            "coach-dashboard" =>
                root == "coach" && (segments.Length == 1 || segments.Contains("dashboard")),

            "trainee-orders" =>
                (root == "coach" && segments.Contains("trainee-orders")) ||
                root == "trainee-orders",

            "reports" =>
                root == "reports" ||
                (root == "admin" && path.Contains("reports")),

            _ => false
        };
    }
}
