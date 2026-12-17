using System;
using System.Collections.Generic;
using System.Text;

namespace GreenPlate.Classes
{
    public class User
    {
        public int Id { get; set; }
        public string Email { get; set; }
        public string Role { get; set; } = "student";

        // Das ListView zeigt ToString() an
        public override string ToString() => $"{Email} ({Role})";
    }
}
