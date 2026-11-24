using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace CrossFrameworkTestProject;

// Nothing in source creates LocalCollection, so only a subscription through ObservableCollection<int> can run its accessors.
internal sealed class LocalCollection : ObservableCollection<int>
{
   private NotifyCollectionChangedEventHandler? _handlers;

   public override event NotifyCollectionChangedEventHandler? CollectionChanged
   {
      add => _handlers += value;
      remove => _handlers -= value;
   }
}

public static class CollectionUses
{
   public static void Watch(ObservableCollection<int> items, NotifyCollectionChangedEventHandler handler) => items.CollectionChanged += handler;

   public static void Unwatch(ObservableCollection<int> items, NotifyCollectionChangedEventHandler handler) => items.CollectionChanged -= handler;
}
