using System;

namespace Bliss.Core
{
    // Lowest runs first
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class OrderAttribute : Attribute
    {
        public int Number { get; }
        public OrderAttribute(int number) => Number = number;
    }
}
