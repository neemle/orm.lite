using System;
using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class ConstraintTraversalTests
{
    [Fact]
    public void Shared_negative_constraints_are_examined_once_per_symbol()
    {
        var reads = 0;
        var symbols = 0;

        ITypeParameterSymbol Node(params ITypeSymbol[] children)
        {
            var symbol = DispatchProxy.Create<
                ITypeParameterSymbol, ParameterProxy>();

            var proxy = (ParameterProxy)(object)symbol;
            proxy.Children = ImmutableArray.CreateRange(children);
            proxy.OnRead = () => reads++;
            symbols++;
            return symbol;
        }

        ITypeParameterSymbol left = Node();
        ITypeParameterSymbol right = Node();

        for (var level = 0; level < 7; level++)
        {
            var nextLeft = Node(left, right);
            var nextRight = Node(left, right);
            left = nextLeft;
            right = nextRight;
        }

        var root = Node(left, right);

        var method = Slice.Internal("BuilderCapabilities")
            .GetMethod(
                "IsReferenceBound",
                BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (bool)method.Invoke(null, [root])!;

        Assert.False(result);
        Assert.True(
            reads <= symbols,
            $"Read ConstraintTypes {reads} times for {symbols} symbols.");
    }

    public class ParameterProxy : DispatchProxy
    {
        public ImmutableArray<ITypeSymbol> Children { get; set; }

        public Action OnRead { get; set; } = () => { };

        protected override object? Invoke(
            MethodInfo? targetMethod,
            object?[]? args)
        {
            if (targetMethod!.Name == "get_IsReferenceType")
                return false;

            if (targetMethod.Name == "get_ConstraintTypes")
            {
                OnRead();
                return Children;
            }

            if (targetMethod.Name == "Equals")
                return ReferenceEquals(this, args![0]);

            if (targetMethod.Name == "GetHashCode")
                return System.Runtime.CompilerServices.RuntimeHelpers
                    .GetHashCode(this);

            throw new NotSupportedException(targetMethod.Name);
        }
    }
}
