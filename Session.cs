using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Uptime
{
    public class Session
    {
        public DateTime StartedAt { get; set; }
        public TimeSpan PowerOnDuration { get; set; }
        public TimeSpan SleepDuration { get; set; }
        public bool IsCurrent { get; set; }
        public DateTime? EndedAt { get { return IsCurrent ? null : StartedAt + PowerOnDuration; } }
    }
}
