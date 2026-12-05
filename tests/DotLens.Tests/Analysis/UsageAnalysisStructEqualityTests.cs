using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which members of a struct find_unused_code counts as read by ValueType.Equals and ValueType.GetHashCode
/// whenever the struct is used. See UsageAnalysis.IsReadByValueTypeEquality.
/// </summary>
public class UsageAnalysisStructEqualityTests
{
   /// <summary>
   /// Live code only creates each used struct and never compares one. Nothing creates DeadValue.
   /// </summary>
   [Fact]
   public async Task FindUnused_StructsThatInheritValueTypeEquals_ReportsOnlyWhatValueTypeEqualsDoesNotRead()
   {
      var unused = await UsageAnalysisSource.FindUnusedAsync(
         """
         using System;

         internal struct PlainValue
         {
            private readonly int _code;
            public static int Shared;
            public const int Limit = 1;
            public PlainValue(int code) => _code = code;
            public int Auto { get; }
            public int Backed { get => field; init => field = value; }
            public int Computed => 1;
            public event Action? Raised;
         }

         internal readonly struct ReadOnlyValue
         {
            private readonly int _code;
         }

         internal struct HashedValue
         {
            private int _code;
            public override int GetHashCode() => 0;
         }

         internal struct EquatableValue : IEquatable<EquatableValue>
         {
            private int _code;
            public bool Equals(EquatableValue other) => true;
         }

         internal struct EqualedValue
         {
            private int _code;
            public override bool Equals(object? obj) => obj is EqualedValue;
            public override int GetHashCode() => 0;
         }

         internal struct DeadValue
         {
            private int _code;
         }

         public static class Live
         {
            public static object[] Run() =>
               [new PlainValue(1), new ReadOnlyValue(), new HashedValue(), new EquatableValue(), new EqualedValue()];
         }
         """,
         "PlainValue",
         "ReadOnlyValue",
         "HashedValue",
         "EquatableValue",
         "EqualedValue",
         "DeadValue");

      Assert.Equivalent(
         new[]
         {
            "PlainValue.Shared",
            "PlainValue.Limit",
            "PlainValue.Computed",
            "EqualedValue._code",
            "DeadValue",
            "DeadValue._code",
         },
         unused,
         strict: true);
   }

   /// <summary>
   /// Live code creates a generic struct and a struct nested in a class, but never compares either.
   /// </summary>
   [Theory]
   [InlineData("Box`1", "_value")]
   [InlineData("Outer+Inner", "_code")]
   public async Task IsUsed_FieldOfGenericOrNestedStruct_CountsWhenTheStructIsUsed(string typeName, string memberName)
   {
      var used = await UsageAnalysisSource.IsUsedAsync(
         """
         internal struct Box<T>
         {
            private T _value;
         }

         internal sealed class Outer
         {
            internal struct Inner
            {
               private int _code;
            }
         }

         public static class Live
         {
            public static object[] Run() => [new Box<string>(), new Outer.Inner()];
         }
         """,
         typeName,
         memberName);

      Assert.True(used);
   }

   /// <summary>
   /// A ref struct cannot be boxed, so ValueType.Equals never runs on one. Live code creates DeadRef.
   /// </summary>
   [Fact]
   public async Task IsUsed_FieldOfUsedRefStruct_DoesNotCountValueTypeEquals()
   {
      var used = await UsageAnalysisSource.IsUsedAsync(
         """
         internal ref struct DeadRef
         {
            public int Hidden;
         }

         public static class Live
         {
            public static int Run() => new DeadRef() is var value ? 1 : 0;
         }
         """,
         "DeadRef",
         "Hidden");

      Assert.False(used);
   }

   /// <summary>
   /// Each pair differs only in Code, so Equals of object returns false exactly when it compares Code.
   /// </summary>
   [Fact]
   public void ObjectEquals_OnStructs_ComparesFieldsUnlessTheStructOverridesEqualsOfObject()
   {
      var compared = (
         Hashed: Equals(new HashedOnly { Code = 1 }, new HashedOnly { Code = 2 }),
         Equatable: Equals(new EquatableOnly { Code = 1 }, new EquatableOnly { Code = 2 }),
         Overridden: Equals(new OverridesEquals { Code = 1 }, new OverridesEquals { Code = 2 }));

      Assert.Equal((false, false, true), compared);
   }

   private struct HashedOnly
   {
      public int Code;

      public override readonly int GetHashCode() => 0;
   }

   private struct EquatableOnly : IEquatable<EquatableOnly>
   {
      public int Code;

      public readonly bool Equals(EquatableOnly other) => true;
   }

   private struct OverridesEquals
   {
      public int Code;

      public override readonly bool Equals(object? obj) => obj is OverridesEquals;

      public override readonly int GetHashCode() => 0;
   }
}
