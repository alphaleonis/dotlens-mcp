using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace CrossFrameworkLibrary;

public static class LibraryCollectionUses
{
   public static void Watch(ObservableCollection<int> items, NotifyCollectionChangedEventHandler handler) => items.CollectionChanged += handler;

   public static void Unwatch(ObservableCollection<int> items, NotifyCollectionChangedEventHandler handler) => items.CollectionChanged -= handler;
}
