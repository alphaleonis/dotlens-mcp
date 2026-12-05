using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DotLens.Infrastructure;
using DotLens.Tools.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Checks that the members UsageAnalysis.IsReadByGeneratedRecordCode counts are exactly those that the IL of the
/// compiler's generated ToString, PrintMembers, Equals and GetHashCode of each record reads.
/// </summary>
public class GeneratedRecordReadsTests
{
   private const string Source = """
      using System;
      using System.Text;

      namespace Records;

      internal record Base(int Pos)
      {
         public int PubAuto { get; init; }
         private int PrivAuto { get; init; }
         internal int InternalAuto { get; set; }
         protected int ProtAuto { get; set; }
         public int PubField;
         private int _privField;
         public static int StaticField;
         public const int Const = 1;
         public static int StaticProp { get; set; }
         public int Computed => _privField + 1;
         public int SetOnly { set { } }
         public int PrivateGetter { private get; set; }
         public int ProtectedGetter { protected get; set; }
         public int this[int i] => i;
         public event Action? FieldLike;
         public event Action? Custom { add { } remove { } }
         public virtual int Virt { get; set; }
         public int Semi { get => field; set => field = value; }
         public readonly int ReadonlyField = 1;
         public int ExplicitBacked { get => _backing; init => _backing = value; }
         private int _backing;
         public int Use() => PrivAuto + _privField + PrivateGetter + ProtectedGetter;
      }

      internal record Derived(int Pos, int More) : Base(Pos)
      {
         public override int Virt { get; set; }
         public new int PubAuto { get; init; }
      }

      internal record struct RecStruct(int X)
      {
         private int _y;
         public int Z { get; set; }
         public int Y() => _y;
      }

      internal readonly record struct ReadonlyRecStruct(int X);

      internal sealed record HandToString(int A)
      {
         public int Computed => A;
         public override string ToString() => "hand";
      }

      internal sealed record HandPrint(int A)
      {
         public int Computed => A;
         private bool PrintMembers(StringBuilder builder) => true;
      }

      internal sealed record HandEquality(int A)
      {
         private int _f;
         public bool Equals(HandEquality? other) => true;
         public override int GetHashCode() => 0;
         public int F() => _f;
      }

      internal sealed record HandEqualsOnly(int A)
      {
         public bool Equals(HandEqualsOnly? other) => true;
      }

      internal sealed record SealedContract(int A)
      {
         private Type EqualityContract => typeof(SealedContract);
      }

      internal record SealedToStringBase(int A)
      {
         public sealed override string ToString() => "sealed";
      }

      internal record AfterSealed(int B) : SealedToStringBase(B);

      internal abstract record AbstractBase
      {
         public abstract int Abs { get; }
      }

      internal record Concrete(int Abs) : AbstractBase
      {
         public override int Abs { get; } = Abs;
      }

      internal sealed record Generic<T>(T Value)
      {
         public T? Other { get; init; }
      }
      """;

   private static readonly string[] ReadingMethods =
   [
      WellKnownMemberNames.ObjectToString,
      WellKnownMemberNames.PrintMembersMethodName,
      WellKnownMemberNames.ObjectEquals,
      WellKnownMemberNames.ObjectGetHashCode,
   ];

   private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
      .GetFields(BindingFlags.Public | BindingFlags.Static)
      .Select(field => (OpCode)field.GetValue(null)!)
      .ToDictionary(code => code.Value);

   [Fact]
   public void IsReadByGeneratedRecordCode_EachRecord_CountsExactlyTheMembersItsGeneratedIlReads()
   {
      var compilation = CSharpCompilation.Create(
         "Records",
         [CSharpSyntaxTree.ParseText(Source, new CSharpParseOptions(LanguageVersion.Preview))],
         TestHelpers.CoreReferences,
         new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
      using var image = new MemoryStream();
      var emitted = compilation.Emit(image);
      Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
      image.Position = 0;
      var context = new AssemblyLoadContext("GeneratedRecordReads", isCollectible: true);
      try
      {
         var assembly = context.LoadFromStream(image);
         var records = compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>().Where(type => type.IsRecord).ToList();
         Assert.Equal(14, records.Count);

         foreach (var record in records)
         {
            var type = assembly.GetType(record.MetadataName.Contains('`') ? $"Records.{record.MetadataName}" : $"Records.{record.Name}")
               ?? throw new InvalidOperationException($"{record.Name} loads");
            var sourceMembers = record.GetMembers().Where(RoslynHelpers.IsExplicitSourceSymbol).ToList();
            var sourceNames = sourceMembers.Select(member => member.Name).ToHashSet();

            var counted = sourceMembers.Where(UsageAnalysis.IsReadByGeneratedRecordCode).Select(member => member.Name).ToHashSet();
            var read = ReadByGeneratedIl(type).Where(sourceNames.Contains).ToHashSet();

            Assert.Equal($"{record.Name}: {string.Join(", ", read.Order())}", $"{record.Name}: {string.Join(", ", counted.Order())}");
         }
      }
      finally
      {
         context.Unload();
      }
   }

   /// <summary>
   /// Returns the names of the members of the type that its generated reading methods read: a field by the name of the
   /// property or event it backs, a getter by its property's name, and a hand-written method that they call.
   /// </summary>
   private static HashSet<string> ReadByGeneratedIl(Type type)
   {
      var names = new HashSet<string>();
      var generated = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
         .Where(method => ReadingMethods.Contains(method.Name) && method.IsDefined(typeof(CompilerGeneratedAttribute)));
      foreach (var method in generated)
      {
         foreach (var member in Operands(method).Where(member => member.DeclaringType == type))
         {
            switch (member)
            {
               case FieldInfo field:
                  names.Add(field.Name.StartsWith('<') ? field.Name[1..field.Name.IndexOf('>')] : field.Name);
                  break;
               case MethodInfo { IsSpecialName: true } accessor when accessor.Name.StartsWith("get_", StringComparison.Ordinal):
                  names.Add(accessor.Name["get_".Length..]);
                  break;
               case MethodInfo called when !called.IsDefined(typeof(CompilerGeneratedAttribute)):
                  names.Add(called.Name);
                  break;
            }
         }
      }

      return names;
   }

   private static IEnumerable<System.Reflection.MemberInfo> Operands(MethodInfo method)
   {
      var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
      for (var i = 0; i < il.Length;)
      {
         OpCode code;
         if (il[i] == 0xFE)
         {
            code = OpCodesByValue[unchecked((short)(0xFE00 | il[i + 1]))];
            i += 2;
         }
         else
         {
            code = OpCodesByValue[il[i]];
            i += 1;
         }

         switch (code.OperandType)
         {
            case OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok:
               if (method.Module.ResolveMember(BitConverter.ToInt32(il, i), method.DeclaringType?.GetGenericArguments(), null) is { } member)
                  yield return member;
               i += 4;
               break;
            case OperandType.InlineNone:
               break;
            case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
               i += 1;
               break;
            case OperandType.InlineVar:
               i += 2;
               break;
            case OperandType.InlineI8 or OperandType.InlineR:
               i += 8;
               break;
            case OperandType.InlineSwitch:
               i += 4 + (4 * BitConverter.ToInt32(il, i));
               break;
            default:
               i += 4;
               break;
         }
      }
   }
}
