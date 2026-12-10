using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GymManagementDAL.Entities
{
    public class Membership : BaseEntity
    {

        // StartDate => CreatedAt from BaseEntity
        public DateTime EndDate { get; set; }

        public string Status
        {
            get
            {
                var now = GymManagementDAL.Utilities.BrazilClock.Now;
                if (CreatedAt > now) return "Scheduled";
                return EndDate >= now ? "Active" : "Expired";
            }
        }

        #region Navigation Property
        public int MemberId { get; set; }
        public Member Member { get; set; } = null!;

        public int PlanId { get; set; }
        public Plan Plan { get; set; } = null!;
        #endregion

    }
}
