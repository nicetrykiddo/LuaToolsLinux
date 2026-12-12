using System.Collections.Specialized;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class PagedListRefreshTests
{
    [Fact]
    public void PassiveRefreshKeepsExistingRowsAndScrollPosition()
    {
        var list = new FixtureList();
        object first = new(), second = new(), added = new();
        list.Set([first, second], resetPage: true);
        var visibleRows = list.Items;
        var actions = new List<NotifyCollectionChangedAction>();
        visibleRows.CollectionChanged += (_, args) => actions.Add(args.Action);
        list.ScrollToTop = () => throw new InvalidOperationException("Passive refresh reset scroll.");

        list.Set([added, first, second], resetPage: false);

        Assert.Same(visibleRows, list.Items);
        Assert.Equal([added, first, second], visibleRows);
        Assert.Equal([NotifyCollectionChangedAction.Add], actions);
    }

    private sealed class FixtureList : PagedListViewModel<object>
    {
        public void Set(IEnumerable<object> items, bool resetPage) => SetFiltered(items, resetPage);
    }
}
