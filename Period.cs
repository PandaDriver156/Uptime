using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Uptime
{
    public class Period : Session
    {
        public DateTime EndedAt { get; set; }
        public int SessionCount { get; set; } = 0;
    }
}
