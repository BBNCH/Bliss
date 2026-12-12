using System;

namespace Bliss.Core
{
    public static class Phase
    {
        public const int Current = 11;
    }

    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class PhaseAttribute : Attribute
    {
        public int Number { get; }
        public PhaseAttribute(int number) => Number = number;
    }
}
