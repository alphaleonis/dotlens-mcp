using System.Collections;
using System.Runtime.CompilerServices;

namespace CoreTestProject.Calls;

// Each method of ReportedInsertedCalls makes a written call and an inserted call to the same member, of a kind that
// find-references reports itself within one target framework.

public interface IReportedCursor
{
   int Current { get; }

   bool MoveNext();
}

public sealed class ReportedCursor : IReportedCursor
{
   public int Current => 0;

   public bool MoveNext() => false;
}

public interface IReportedRows
{
   IReportedCursor GetEnumerator();
}

public sealed class ReportedRows : IReportedRows
{
   public IReportedCursor GetEnumerator() => new ReportedCursor();
}

public interface IReportedPair
{
   void Deconstruct(out int first, out int second);
}

public sealed class ReportedPair : IReportedPair
{
   public void Deconstruct(out int first, out int second) => (first, second) = (1, 2);
}

public interface IReportedWaitable
{
   TaskAwaiter<int> GetAwaiter();
}

public sealed class ReportedWaitable : IReportedWaitable
{
   public TaskAwaiter<int> GetAwaiter() => Task.FromResult(1).GetAwaiter();
}

public interface IReportedAdder
{
   void Add(int item);
}

public static class ReportedInsertedCalls
{
   public static int ReadRows(IReportedRows rows)
   {
      var cursor = rows.GetEnumerator();
      _ = cursor.MoveNext();
      var total = cursor.Current;
      foreach (var row in rows)
      {
         total += row;
      }

      return total;
   }

   public static int SplitPair(IReportedPair pair)
   {
      pair.Deconstruct(out _, out _);
      var (first, second) = pair;
      return first + second;
   }

   public static async Task<int> WaitFor(IReportedWaitable waitable)
   {
      _ = waitable.GetAwaiter();
      return await waitable;
   }

   public static T Fill<T>(T adder)
      where T : IReportedAdder, IEnumerable, new()
   {
      adder.Add(0);
      return new T { 1 };
   }
}
