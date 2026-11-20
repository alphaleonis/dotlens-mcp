using DotLens.Tools.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DotLens.Tests.Analysis;

/// <summary>
/// Covers which calls through a base or interface member make find_unused_code count an override or an interface
/// implementation as called, by the static type of the value that each call is made on.
/// </summary>
public class UsageAnalysisDispatchTests
{
   private static CancellationToken CT => TestContext.Current.CancellationToken;

   private const string DynamicSkip = "dotlens-r1yq: find-references does not report calls on a dynamic value, so none of them counts.";

   // Nothing creates Dead or DeadValue, so only a call through a base or interface member can run their overrides.
   // Live.Run is public, so it runs, while the internal Dead and DeadValue are no roots.
   private const string ObjectOverrides = """
      using System;

      public interface IHandle { }
      public interface IUnrelated { }
      public class HandleBase { }

      internal sealed class Dead : HandleBase, IHandle, IDisposable
      {
         public void Dispose() => Released();
         public override string ToString() => Printed();
         public override bool Equals(object? obj) => Compared();
         public override int GetHashCode() => Hashed();
         private string Printed() => "dead";
         private bool Compared() => false;
         private int Hashed() => 0;
         private void Released() { }
      }

      internal struct DeadValue : IHandle
      {
         public override string ToString() => PrintedValue();
         private string PrintedValue() => "dead";
      }

      public sealed class SealedOther
      {
         public override string ToString() => "";
         public override bool Equals(object? obj) => false;
         public override int GetHashCode() => 0;
      }

      public class OpenOther
      {
         public override string ToString() => "";
         public override bool Equals(object? obj) => false;
         public override int GetHashCode() => 0;
      }

      public class PlainOther { }

      public struct OtherValue { }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes one call. See ReferenceSearch.FindDispatchedReferencesAsync.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(SealedOther other) => other.ToString();", "Dead", "Printed", false)]
   [InlineData("public static bool Run(SealedOther other) => other.Equals(null);", "Dead", "Compared", false)]
   [InlineData("public static int Run(SealedOther other) => other.GetHashCode();", "Dead", "Hashed", false)]
   [InlineData("public static string Run(OpenOther other) => other.ToString();", "Dead", "Printed", false)]
   [InlineData("public static bool Run(OpenOther other) => other.Equals(null);", "Dead", "Compared", false)]
   [InlineData("public static int Run(OpenOther other) => other.GetHashCode();", "Dead", "Hashed", false)]
   [InlineData("public static string? Run(PlainOther other) => other.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string? Run(int[] values) => values.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string? Run(object value) => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static bool Run(object value) => value.Equals(null);", "Dead", "Compared", true)]
   [InlineData("public static int Run(object value) => value.GetHashCode();", "Dead", "Hashed", true)]
   [InlineData("public static string? Run(IHandle handle) => handle.ToString();", "Dead", "Printed", true)]
   [InlineData("public static bool Run(IHandle handle) => handle.Equals(null);", "Dead", "Compared", true)]
   [InlineData("public static string? Run(IUnrelated value) => value.ToString();", "Dead", "Printed", false)]
   [InlineData("public static int Run(IUnrelated value) => value.GetHashCode();", "Dead", "Hashed", false)]
   [InlineData("public static string? Run(HandleBase handle) => handle.ToString();", "Dead", "Printed", true)]
   [InlineData("public static bool Run(HandleBase handle) => handle.Equals(null);", "Dead", "Compared", true)]
   [InlineData("public static int Run(HandleBase handle) => handle.GetHashCode();", "Dead", "Hashed", true)]
   [InlineData("public static string? Run(HandleBase? handle) => handle?.ToString();", "Dead", "Printed", true)]
   [InlineData("public static Func<string?> Run(HandleBase handle) => handle.ToString;", "Dead", "Printed", true)]
   [InlineData("public static Func<string?> Run(PlainOther other) => other.ToString;", "Dead", "Printed", false)]
   [InlineData("public static string? Run<T>(T value) => value?.ToString();", "Dead", "Printed", true)]
   [InlineData("public static int Run<T>(T value) where T : notnull => value.GetHashCode();", "Dead", "Hashed", true)]
   [InlineData("public static string? Run<T>(T value) where T : IHandle => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string? Run<T>(T value) where T : HandleBase => value.ToString();", "Dead", "Printed", true)]
   [InlineData("public static string? Run<T>(T value) where T : IUnrelated => value.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string? Run<T>(T value) where T : OpenOther => value.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string? Run<T>(T value) where T : struct => value.ToString();", "Dead", "Printed", false)]
   [InlineData("public static string? Run<T>(T value) where T : struct => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(object value) => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(ValueType value) => value.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(IHandle handle) => handle.ToString();", "DeadValue", "PrintedValue", true)]
   [InlineData("public static string? Run(IUnrelated value) => value.ToString();", "DeadValue", "PrintedValue", false)]
   [InlineData("public static string? Run(OtherValue value) => value.ToString();", "DeadValue", "PrintedValue", false)]
   [InlineData("public static string? Run(HandleBase handle) => handle.ToString();", "DeadValue", "PrintedValue", false)]
   [InlineData("public static string Run(object value) => $\"{(Dead)value}\";", "Dead", "Printed", true)]
   [InlineData("public static string Run(object value) => \"handle \" + (Dead)value;", "Dead", "Printed", true)]
   [InlineData("public static void Run(IDisposable value) { using (value) { } }", "Dead", "Released", true)]
   [InlineData("public static void Run(dynamic value) { using (value) { } }", "Dead", "Released", true, Skip = DynamicSkip)]
   [InlineData("public static string Run(dynamic value) => value.ToString();", "Dead", "Printed", true, Skip = DynamicSkip)]
   public async Task IsUsed_ObjectOverrideCalledThroughBaseMember_CountsWhenReceiverCanHoldItsType(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await IsUsedAsync(ObjectOverrides.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   // Nothing creates Circle, so only a call through a base or interface member can run its members. Live.Run is
   // public, so it runs, while the internal Circle is no root.
   private const string DeclaredMembers = """
      using System;

      public abstract class Shape
      {
         public abstract string Area();
         public virtual string Name() => "shape";
         public abstract int Sides { get; }
         internal string Describe() => Name();
      }

      public interface IMeasured { string Size(); }
      public interface IOtherMeasured { string Size(); }

      internal sealed class Circle : Shape, IMeasured
      {
         public override string Area() => CircleArea();
         public override string Name() => CircleName();
         public override int Sides => CircleSides();
         public string Size() => CircleSize();
         private string CircleArea() => "";
         private string CircleName() => "";
         private int CircleSides() => 0;
         private string CircleSize() => "";
      }

      public sealed class Square : Shape, IMeasured, IOtherMeasured
      {
         public override string Area() => "";
         public override string Name() => "";
         public override int Sides => 4;
         public string Size() => "";
      }

      public sealed class Triangle : Shape
      {
         public override string Area() => "";
         public override int Sides => 3;
      }

      public sealed class Ellipse : Shape
      {
         public override string Area() => "";
         public override string Name() => base.Name();
         public override int Sides => 0;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run makes one call. See ReferenceSearch.FindDispatchedReferencesAsync.
   /// </summary>
   [Theory]
   [InlineData("public static string Run(Square square) => square.Area();", "CircleArea", false)]
   [InlineData("public static string Run(Shape shape) => shape.Area();", "CircleArea", true)]
   [InlineData("public static string Run(Square square) => square.Name();", "CircleName", false)]
   [InlineData("public static string Run(Triangle triangle) => triangle.Name();", "CircleName", false)]
   [InlineData("public static string Run(Shape shape) => shape.Name();", "CircleName", true)]
   [InlineData("public static string Run() => new Ellipse().Name();", "CircleName", false)]
   [InlineData("public static string Run(Shape shape) => shape.Describe();", "CircleName", true)]
   [InlineData("public static int Run(Square square) => square.Sides;", "CircleSides", false)]
   [InlineData("public static int Run(Shape shape) => shape.Sides;", "CircleSides", true)]
   [InlineData("public static string Run(IMeasured measured) => measured.Size();", "CircleSize", true)]
   [InlineData("public static string Run(IOtherMeasured measured) => measured.Size();", "CircleSize", false)]
   [InlineData("public static string Run(Square square) => square.Size();", "CircleSize", false)]
   [InlineData("public static Func<string> Run(Shape shape) => shape.Area;", "CircleArea", true)]
   [InlineData("public static Func<string> Run(Square square) => square.Area;", "CircleArea", false)]
   [InlineData("public static string Run<T>(T shape) where T : Shape => shape.Area();", "CircleArea", true)]
   [InlineData("public static string Run<T>(T measured) where T : IMeasured => measured.Size();", "CircleSize", true)]
   [InlineData("public static string Run<T>(T measured) where T : IOtherMeasured => measured.Size();", "CircleSize", false)]
   [InlineData("public static string Run(dynamic shape) => shape.Area();", "CircleArea", true, Skip = DynamicSkip)]
   public async Task IsUsed_DeclaredMemberCalledThroughBaseMember_CountsWhenReceiverCanHoldItsType(
      string run, string memberName, bool expected)
   {
      var used = await IsUsedAsync(DeclaredMembers.Replace("{{run}}", run), "Circle", memberName);

      Assert.Equal(expected, used);
   }

   // Nothing creates DeadPair or DeadPairLike, so only a deconstruction through Pair or IPairLike can run their
   // Deconstruct.
   private const string Deconstructions = """
      using System;
      using System.Collections.Generic;

      public class Pair
      {
         public virtual void Deconstruct(out int first, out int second) => (first, second) = (0, 0);
      }

      public sealed class OtherPair : Pair { }

      internal sealed class DeadPair : Pair
      {
         public override void Deconstruct(out int first, out int second) => (first, second) = (Split(), 0);
         private int Split() => 0;
      }

      public interface IPairLike
      {
         void Deconstruct(out int first, out int second);
      }

      internal sealed class DeadPairLike : IPairLike
      {
         public void Deconstruct(out int first, out int second) => (first, second) = (Joined(), 0);
         private int Joined() => 0;
      }

      public static class Live
      {
         {{run}}
      }
      """;

   /// <summary>
   /// Live.Run deconstructs a Pair or an IPairLike that a tuple holds, so the nested Deconstruct is made on the
   /// tuple element. See ImplicitCalls.GetReceiverTypes.
   /// </summary>
   [Theory]
   [InlineData("public static int Run(Pair pair) { var ((a, b), c) = (pair, 1); return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(Pair pair) { int a, b, c; ((a, b), c) = (pair, 1); return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(Func<(Pair, int)> make) { var ((a, b), c) = make(); return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(List<(Pair, int)> pairs) { foreach (var ((a, b), c) in pairs) return a; return 0; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(ValueTuple<int, (Pair Left, int Right)> t) { var (c, ((a, b), d)) = t; return a; }", "DeadPair", "Split", true)]
   [InlineData("public static int Run(OtherPair pair) { var ((a, b), c) = (pair, 1); return a; }", "DeadPair", "Split", false)]
   [InlineData("public static int Run(IPairLike pair) { var ((a, b), c) = (pair, 1); return a; }", "DeadPairLike", "Joined", true)]
   public async Task IsUsed_DeconstructOfTupleElement_CountsWhenElementCanHoldItsType(
      string run, string typeName, string memberName, bool expected)
   {
      var used = await IsUsedAsync(Deconstructions.Replace("{{run}}", run), typeName, memberName);

      Assert.Equal(expected, used);
   }

   private static async Task<bool> IsUsedAsync(string source, string typeName, string memberName)
   {
      var workspace = new AdhocWorkspace();
      var projectId = ProjectId.CreateNewId();
      var solution = workspace.CurrentSolution
         .AddProject(ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "Dispatch",
            "Dispatch",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
               .WithNullableContextOptions(NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences:
            [
               .. TestHelpers.CoreReferences,
               MetadataReference.CreateFromFile(typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly.Location),
               MetadataReference.CreateFromFile(typeof(System.Runtime.CompilerServices.DynamicAttribute).Assembly.Location),
            ]))
         .AddDocument(DocumentId.CreateNewId(projectId), "Dispatch.cs", SourceText.From(source));
      var compilation = await solution.Projects.Single().GetCompilationAsync(CT)
         ?? throw new InvalidOperationException("Dispatch compiles");
      Assert.Empty(compilation.GetDiagnostics(CT).Where(d => d.Severity == DiagnosticSeverity.Error));
      var type = compilation.GetTypeByMetadataName(typeName) ?? throw new InvalidOperationException($"{typeName} resolves");

      var usage = new UsageAnalysis(solution, new FrameworkEntryPoints(null));
      return await usage.IsUsedAsync(type.GetMembers(memberName).Single(), CT);
   }
}
