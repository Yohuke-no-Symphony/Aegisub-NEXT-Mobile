using Xunit;

namespace AegiNext.Mobile.AndroidApp;

public sealed class WorkbenchMenuTests
{
    [Fact]
    public void BackRestoresEachParentAndTheChosenItem()
    {
        var menu = new WorkbenchMenuState([
            new("Root 1"),
            new("Root 2", Children: () => [new("Middle", Children: () => [new("Leaf")])])
        ]);
        menu.Activate(1);
        menu.Activate(0);
        Assert.Equal("Leaf", menu.Items.Single().Label);
        menu.Back();
        Assert.Equal("Middle", menu.Items.Single().Label);
        menu.Back();
        Assert.Equal(1, menu.FocusIndex);
        Assert.Equal("Root 2", menu.Items[menu.FocusIndex].Label);
        menu.Back();
        Assert.True(menu.Closed);
    }

    [Fact]
    public void DisabledEmptyAndDismissedOptionsNeverExecute()
    {
        var called = false;
        var menu = new WorkbenchMenuState([new("Disabled"), new("Empty", Children: () => []), new("Action", () => called = true)]);
        Assert.False(menu.Items[0].Enabled);
        Assert.Null(menu.Activate(0));
        Assert.Null(menu.Activate(1));
        Assert.False(menu.Closed);
        menu.Close();
        menu.Activate(2)?.Invoke();
        Assert.False(called);
    }

    [Fact]
    public void SelectedRowStartsInViewAndLeafActionIsDispatchedAtMostOnceAfterClose()
    {
        var dispatched = 0;
        var menu = new WorkbenchMenuState(Enumerable.Range(0, 1500)
            .Select(index => new WorkbenchMenuItem(index.ToString(), () => dispatched++, Selected: index == 1499)));
        Assert.Equal(1499, menu.FocusIndex);
        var action = menu.Activate(1499);
        Assert.True(menu.Closed);
        Assert.Equal(0, dispatched);
        action!();
        menu.Activate(1499)?.Invoke();
        Assert.Equal(1, dispatched);
    }

    [Theory]
    [InlineData(40, 80, 5, 85)]
    [InlineData(320, 360, 5, 195)]
    [InlineData(180, 220, 5, 225)]
    public void PrefersBelowOtherwiseFlipsAbove(int top, int bottom, int gap, int expected)
    {
        var safe = new WorkbenchMenuBounds(10, 20, 300, 380);
        var popup = safe.Place(40, top, bottom, 220, 120, gap);
        Assert.Equal(new WorkbenchMenuBounds(10, expected, 220, 120), popup);
    }

    [Fact]
    public void ScrollsLongListsWithinTheLargerSideOfAKeyboardReducedViewport()
    {
        var safe = new WorkbenchMenuBounds(20, 30, 350, 300);
        var popup = safe.Place(360, 210, 230, 270, 3000, 6);
        Assert.Equal(new WorkbenchMenuBounds(100, 30, 270, 174), popup);
    }

    [Fact]
    public void FitsTouchAndOversizedLabelsInsideNarrowOrRotatedWindow()
    {
        var small = new WorkbenchMenuBounds(35, 50, 160, 120);
        Assert.Equal(new WorkbenchMenuBounds(35, 68, 160, 102), small.Place(5, 64, 64, 275, 400, 4));
        var rotated = new WorkbenchMenuBounds(64, 14, 800, 210);
        Assert.Equal(new WorkbenchMenuBounds(64, 14, 275, 210), rotated.Place(10, 14, 224, 275, 400, 4));
    }
}
