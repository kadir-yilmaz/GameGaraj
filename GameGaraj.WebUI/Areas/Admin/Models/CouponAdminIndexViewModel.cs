using GameGaraj.WebUI.Models.Campaigns;

namespace GameGaraj.WebUI.Areas.Admin.Models
{
    public class CouponAdminIndexViewModel
    {
        public List<CouponViewModel> Coupons { get; set; } = new();
        public List<CouponRewardRuleViewModel> RewardRules { get; set; } = new();
        public string ActiveTab { get; set; } = "coupons";
    }
}
