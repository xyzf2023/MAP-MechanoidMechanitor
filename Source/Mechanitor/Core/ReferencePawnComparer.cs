using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Verse;

namespace MAP_MechanoidMechanitor
{
    internal sealed class ReferencePawnComparer : IEqualityComparer<Pawn>
    {
        internal static readonly ReferencePawnComparer Instance = new ReferencePawnComparer();
        public bool Equals(Pawn? x, Pawn? y) => ReferenceEquals(x, y);
        public int GetHashCode(Pawn pawn) => RuntimeHelpers.GetHashCode(pawn);
    }
}
