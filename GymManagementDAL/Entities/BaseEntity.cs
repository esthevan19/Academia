using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GymManagementDAL.Entities
{
    public abstract class BaseEntity
    {
        public int Id { get; set; }
        public DateTime CreatedAt { get; set; } = GymManagementDAL.Utilities.BrazilClock.Now;
        public DateTime? UpdatedAt { get; set; }
    }
}
