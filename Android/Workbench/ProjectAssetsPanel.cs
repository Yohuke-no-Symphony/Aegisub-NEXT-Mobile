using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ProjectAssetsPanel : LinearLayout
{
    private const int WIDE_PANE = 440;
    private readonly WorkbenchUi ui;
    private readonly IWorkbenchHost host;
    private readonly Func<string?> selectedTrack;
    private readonly ProjectAssetBrowserState state;
    private readonly Action<JsonObject> selectClip;
    private readonly FrameLayout import;
    private readonly LinearLayout operationStatus;
    private readonly ProgressBar operationProgress;
    private readonly TextView operationMessage;
    private readonly TextView cancelOperation;
    private readonly EditText search;
    private readonly View clearSearch;
    private readonly LinearLayout narrowBar;
    private readonly LinearLayout wideModes;
    private readonly LinearLayout modes;
    private readonly FrameLayout listMode;
    private readonly FrameLayout gridMode;
    private readonly LinearLayout folderButton;
    private readonly TextView folderPath;
    private readonly WorkbenchIcon folderArrow;
    private readonly LinearLayout folderPane;
    private readonly LinearLayout folderRows;
    private readonly View folderDivider;
    private readonly FrameLayout content;
    private readonly ListView items;
    private readonly TextView empty;
    private ProjectAssetBrowser browser;
    private int paneWidth;
    private bool wide;
    private bool assetBusy;

    internal ProjectAssetsPanel(WorkbenchUi ui, Func<string?> selectedTrack, ProjectAssetBrowserState state,
        Action<JsonObject> selectClip) : base(ui.Activity)
    {
        this.ui = ui;
        host = ui.Host;
        this.selectedTrack = selectedTrack;
        this.state = state;
        this.selectClip = selectClip;
        state.Synchronize(host.State.Text("id"));
        browser = new(host.State["assetLibrary"]);
        Id = Resource.Id.assets_panel;
        Orientation = Orientation.Vertical;
        FocusableInTouchMode = true;
        SetBackgroundColor(ui.Panel);

        var toolbar = ui.Stack(true);
        toolbar.SetPadding(ui.Unit(8), ui.Unit(4), ui.Unit(8), ui.Unit(4));
        toolbar.SetGravity(GravityFlags.CenterVertical);
        var searchField = ui.Stack(true);
        searchField.SetGravity(GravityFlags.CenterVertical);
        searchField.SetPadding(ui.Unit(6), 0, ui.Unit(2), 0);
        searchField.Background = ui.Background(ui.Inset, 6);
        searchField.AddView(ui.Icon("search", ui.Secondary, 16), ui.Unit(20), -1);
        search = new(ui.Activity)
        {
            Id = Resource.Id.assets_search,
            Text = state.Search,
            Hint = ui.L("搜索素材"),
            ContentDescription = ui.L("搜索素材"),
            TextSize = 13,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            ImeOptions = ImeAction.Search
        };
        search.SetSingleLine();
        search.SetTextColor(ui.Foreground);
        search.SetHintTextColor(ui.Secondary);
        search.SetPadding(ui.Unit(3), 0, ui.Unit(2), 0);
        search.SetBackgroundColor(Color.Transparent);
        searchField.AddView(search, WorkbenchUi.Grow(true));
        clearSearch = IconButton("清除搜索", Resource.Drawable.assets_close, () => search.Text = "", ui.Secondary);
        searchField.AddView(clearSearch, ui.Unit(30), -1);
        toolbar.AddView(searchField, new LinearLayout.LayoutParams(0, ui.Unit(34), 1));

        import = IconButton("导入图片", Resource.Drawable.assets_image_add, Import, ui.Accent);
        import.Id = Resource.Id.assets_import;
        toolbar.AddView(import, ui.Unit(36), ui.Unit(36));
        wideModes = ui.Stack(true);
        toolbar.AddView(wideModes, -2, ui.Unit(32));
        var menu = ui.IconButton("素材操作", "more", () => ShowActions(toolbar.FindViewById(Resource.Id.assets_actions)!), ui.Accent);
        menu.Id = Resource.Id.assets_actions;
        toolbar.AddView(menu, ui.Unit(36), ui.Unit(36));
        AddView(toolbar, -1, -2);

        narrowBar = ui.Stack(true);
        narrowBar.SetPadding(ui.Unit(8), 0, ui.Unit(9), ui.Unit(4));
        narrowBar.SetGravity(GravityFlags.CenterVertical);
        folderButton = ui.Stack(true);
        folderButton.Id = Resource.Id.assets_folders;
        folderButton.SetGravity(GravityFlags.CenterVertical);
        folderButton.Focusable = true;
        folderButton.Click += (_, _) =>
        {
            state.ShowingFolders = !state.ShowingFolders;
            UpdateNavigation();
        };
        folderButton.AddView(ui.Icon("folder", ui.Accent, 15), ui.Unit(17), -1);
        folderPath = ui.Label("", 13);
        folderPath.SetPadding(ui.Unit(5), 0, ui.Unit(1), 0);
        folderPath.SetSingleLine();
        folderPath.Ellipsize = TextUtils.TruncateAt.End;
        folderButton.AddView(folderPath, WorkbenchUi.Grow(true));
        folderArrow = ui.Icon("chevron", ui.Accent, 13);
        folderButton.AddView(folderArrow, ui.Unit(24), -1);
        narrowBar.AddView(folderButton, new LinearLayout.LayoutParams(0, ui.Unit(34), 1));

        modes = ui.Stack(true);
        modes.Id = Resource.Id.assets_view_mode;
        modes.SetPadding(ui.Unit(2), ui.Unit(2), ui.Unit(2), ui.Unit(2));
        modes.Background = ui.Background(ui.Inset, 7);
        listMode = IconButton("列表视图", Resource.Drawable.assets_list, () => SetMode(false), ui.Secondary);
        listMode.Id = Resource.Id.assets_view_list;
        gridMode = IconButton("图标视图", Resource.Drawable.assets_grid, () => SetMode(true), ui.Secondary);
        gridMode.Id = Resource.Id.assets_view_icons;
        modes.AddView(listMode, ui.Unit(38), ui.Unit(28));
        modes.AddView(gridMode, ui.Unit(38), ui.Unit(28));
        narrowBar.AddView(modes, -2, -2);
        AddView(narrowBar, -1, -2);

        operationStatus = ui.Stack(true);
        operationStatus.SetPadding(ui.Unit(8), 0, ui.Unit(8), ui.Unit(4));
        operationStatus.SetGravity(GravityFlags.CenterVertical);
        operationProgress = new(ui.Activity) { Indeterminate = true, ImportantForAccessibility = ImportantForAccessibility.No };
        operationStatus.AddView(operationProgress, ui.Unit(22), ui.Unit(22));
        operationMessage = ui.Label("", 13);
        operationMessage.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        operationStatus.AddView(operationMessage, new LinearLayout.LayoutParams(0, -2, 1));
        cancelOperation = ui.Button("取消", () => host.Perform("cancelAssetOperation"));
        cancelOperation.Id = Resource.Id.assets_cancel_operation;
        operationStatus.AddView(cancelOperation, -2, -2);
        AddView(operationStatus, -1, -2);
        AddView(ui.Separator(), -1, ui.Unit(1));

        var split = ui.Stack(true);
        folderPane = ui.Stack();
        folderPane.SetBackgroundColor(ui.Inset);
        var folderHeader = ui.Stack(true);
        folderHeader.SetPadding(ui.Unit(8), 0, ui.Unit(6), 0);
        var folderTitle = ui.Label(ui.L("文件夹"), 12);
        folderTitle.SetTextColor(ui.Secondary);
        folderTitle.SetPadding(0, 0, 0, 0);
        folderTitle.AccessibilityHeading = true;
        folderHeader.AddView(folderTitle, WorkbenchUi.Grow(true));
        var addFolder = IconButton("新建文件夹", Resource.Drawable.assets_folder_add, AddFolder, ui.Accent);
        addFolder.Id = Resource.Id.assets_add_folder;
        folderHeader.AddView(addFolder, ui.Unit(34), -1);
        folderPane.AddView(folderHeader, -1, ui.Unit(33));
        folderRows = ui.Stack();
        folderRows.SetPadding(ui.Unit(4), 0, ui.Unit(4), 0);
        folderPane.AddView(ui.Scroll(folderRows), WorkbenchUi.Grow());
        split.AddView(folderPane, -1, -1);
        folderDivider = ui.Separator();
        split.AddView(folderDivider, ui.Unit(1), -1);

        content = new(ui.Activity);
        items = new(ui.Activity)
        {
            Id = Resource.Id.assets_entries,
            Divider = null,
            ItemsCanFocus = true,
            DescendantFocusability = DescendantFocusability.AfterDescendants
        };
        items.SetClipToPadding(false);
        items.SetPadding(ui.Unit(6), ui.Unit(6), ui.Unit(6), ui.Unit(6));
        content.AddView(items, -1, -1);
        empty = ui.Label("", 13);
        empty.SetTextColor(ui.Secondary);
        empty.Gravity = GravityFlags.Center;
        content.AddView(empty, -1, -1);
        split.AddView(content, WorkbenchUi.Grow(true));
        AddView(split, WorkbenchUi.Grow());

        search.TextChanged += (_, _) =>
        {
            state.Search = search.Text ?? "";
            if (state.Search.Length > 0)
            {
                state.ShowingFolders = false;
            }
            UpdateNavigation();
            ShowEntries(true);
        };
        Refresh(true);
    }

    private bool Grid => host.Settings.At("AssetBrowser.ViewMode")?.ToString() == "1";

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        host.Changed += HostChanged;
        Refresh(false);
    }

    protected override void OnDetachedFromWindow()
    {
        host.Changed -= HostChanged;
        base.OnDetachedFromWindow();
    }

    protected override void OnSizeChanged(int width, int height, int oldWidth, int oldHeight)
    {
        base.OnSizeChanged(width, height, oldWidth, oldHeight);
        if (width != oldWidth)
        {
            Post(() =>
            {
                if (IsAttachedToWindow && Width != paneWidth)
                {
                    paneWidth = Width;
                    Refresh(false);
                }
            });
        }
    }

    private void HostChanged() => Post(() =>
    {
        if (IsAttachedToWindow)
        {
            Refresh(false);
        }
    });

    private void Refresh(bool resetPosition)
    {
        state.Synchronize(host.State.Text("id"));
        browser = new(host.State["assetLibrary"]);
        if (browser.Folder(state.Folder) is null)
        {
            state.Folder = null;
        }
        if (search.Text != state.Search)
        {
            search.Text = state.Search;
            search.SetSelection(search.Length());
        }
        var expanded = paneWidth >= ui.Unit(WIDE_PANE);
        if (expanded != wide)
        {
            wide = expanded;
            (modes.Parent as ViewGroup)?.RemoveView(modes);
            (wide ? wideModes : narrowBar).AddView(modes, -2, -2);
        }
        UpdateMode(listMode, !Grid);
        UpdateMode(gridMode, Grid);
        UpdateOperation();
        UpdateNavigation();
        ShowFolders();
        ShowEntries(resetPosition);
    }

    private void UpdateOperation()
    {
        var operation = host.Query(new() { ["kind"] = "assetOperation" });
        assetBusy = operation.Flag("busy");
        var cancelling = operation.Flag("cancelling");
        var failure = operation.Text("failure");
        operationStatus.Visibility = assetBusy || failure.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        operationProgress.Visibility = cancelOperation.Visibility = assetBusy ? ViewStates.Visible : ViewStates.Gone;
        cancelOperation.Enabled = !cancelling;
        import.Enabled = !assetBusy;
        import.Alpha = assetBusy ? .45f : 1;
        operationMessage.SetTextColor(assetBusy ? ui.Secondary : WorkbenchDesign.Color("warning", ui.Dark));
        operationMessage.Text = assetBusy
            ? ui.L(cancelling ? "正在取消" : operation.Text("action") == "relinkImage" ? "重新授权原文件" : "导入图片")
            : ui.L(failure);
    }

    private void UpdateNavigation()
    {
        narrowBar.Visibility = wide ? ViewStates.Gone : ViewStates.Visible;
        wideModes.Visibility = wide ? ViewStates.Visible : ViewStates.Gone;
        clearSearch.Visibility = state.Search.Length == 0 ? ViewStates.Gone : ViewStates.Visible;
        folderPane.Visibility = wide || state.ShowingFolders ? ViewStates.Visible : ViewStates.Gone;
        folderDivider.Visibility = wide ? ViewStates.Visible : ViewStates.Gone;
        content.Visibility = wide || !state.ShowingFolders ? ViewStates.Visible : ViewStates.Gone;
        var folderWidth = (float)Math.Clamp(host.Settings.At("AssetBrowser")?.Number("FolderPaneWidth", 140) ?? 140, 80, 640);
        var width = wide ? Math.Min(ui.Unit(folderWidth), (int)(paneWidth * .45f)) : -1;
        if (folderPane.LayoutParameters!.Width != width)
        {
            folderPane.LayoutParameters = new LinearLayout.LayoutParams(width, -1);
        }
        folderPath.Text = browser.Folder(state.Folder) is { } folder ? browser.Path(folder) : ui.L("根目录");
        folderButton.ContentDescription = $"{ui.L("文件夹")}, {folderPath.Text}";
        folderButton.Selected = state.ShowingFolders;
        folderArrow.Rotation = state.ShowingFolders ? 180 : 0;
    }

    private void ShowFolders()
    {
        folderRows.RemoveAllViews();
        folderRows.AddView(FolderRow(null, 0, false), -1, ui.Unit(34));
        foreach (var (folder, depth, hasChildren) in browser.Tree(state.CollapsedFolders))
        {
            folderRows.AddView(FolderRow(folder, depth + 1, hasChildren), -1, ui.Unit(34));
        }
    }

    private View FolderRow(JsonObject? folder, int depth, bool hasChildren)
    {
        var id = (string?)folder?["id"];
        var row = ui.Stack(true);
        row.SetPadding(ui.Unit(Math.Min(depth, 5) * 7), 0, 0, 0);
        if (hasChildren && id is not null)
        {
            var collapsed = state.CollapsedFolders.Contains(id);
            var arrow = ui.IconButton(collapsed ? "展开" : "折叠", collapsed ? "chevronForward" : "chevron", () =>
            {
                if (!state.CollapsedFolders.Remove(id))
                {
                    state.CollapsedFolders.Add(id);
                }
                ShowFolders();
            }, ui.Accent);
            row.AddView(arrow, ui.Unit(25), -1);
        }
        var button = ui.Stack(true);
        button.SetGravity(GravityFlags.CenterVertical);
        button.SetPadding(ui.Unit(5), 0, ui.Unit(5), 0);
        button.Focusable = true;
        button.Selected = id == state.Folder;
        if (button.Selected)
        {
            button.Background = ui.Background(WorkbenchUi.WithOpacity(ui.Accent, .2f), 5);
        }
        button.AddView(ui.Icon("folder", button.Selected ? ui.Accent : ui.Foreground, 15), ui.Unit(16), -1);
        var name = ui.Label(folder?.Text("name") ?? ui.L("根目录"), 13);
        name.SetSingleLine();
        name.Ellipsize = TextUtils.TruncateAt.End;
        name.SetPadding(ui.Unit(5), 0, 0, 0);
        button.AddView(name, WorkbenchUi.Grow(true));
        button.Click += (_, _) =>
        {
            state.Folder = id;
            state.ShowingFolders = false;
            state.Search = "";
            Refresh(true);
        };
        if (folder is not null)
        {
            button.LongClick += (_, args) =>
            {
                args.Handled = true;
                ShowMenu(button, (menu, actions) => FolderActions(menu, actions, folder));
            };
        }
        row.AddView(button, WorkbenchUi.Grow(true));
        return row;
    }

    private void ShowEntries(bool resetPosition)
    {
        var query = state.Search.Trim();
        var entries = browser.Find(state.Folder, query, false);
        var references = browser.Find(state.Folder, query, true);
        var hasEntries = entries.Length > 0 || references.Length > 0;
        items.Visibility = hasEntries ? ViewStates.Visible : ViewStates.Gone;
        empty.Visibility = hasEntries ? ViewStates.Gone : ViewStates.Visible;
        if (!hasEntries)
        {
            empty.Text = ui.L(query.Length == 0 ? "此文件夹中没有素材" : "没有匹配的素材");
            items.Adapter = null;
            return;
        }
        var thumbnail = (int)Math.Clamp(host.Settings.At("AssetBrowser")?.Number("ThumbnailSize", 64) ?? 64, 48, 192);
        var contentWidth = wide ? paneWidth - folderPane.LayoutParameters!.Width - ui.Unit(1) : paneWidth;
        var columns = Grid ? Math.Max(1, (contentWidth - ui.Unit(4)) / ui.Unit(thumbnail + 24)) : 1;
        var position = resetPosition ? 0 : items.FirstVisiblePosition;
        var top = resetPosition ? 0 : (items.GetChildAt(0)?.Top ?? items.PaddingTop) - items.PaddingTop;
        var adapter = new ProjectAssetRowsAdapter(ui, Grid, columns, thumbnail, entries, references, AssetActions);
        items.Adapter = adapter;
        items.SetSelectionFromTop(Math.Clamp(position, 0, adapter.Count - 1), top);
    }

    private FrameLayout IconButton(string title, int drawable, Action action, Color color)
    {
        var button = new FrameLayout(ui.Activity) { Focusable = true, ContentDescription = ui.L(title), TooltipText = ui.L(title) };
        var icon = new ImageView(ui.Activity) { ImportantForAccessibility = ImportantForAccessibility.No };
        icon.SetImageResource(drawable);
        icon.SetColorFilter(color);
        button.AddView(icon, new FrameLayout.LayoutParams(ui.Unit(19), ui.Unit(19), GravityFlags.Center));
        button.Click += (_, _) => ui.Run(action);
        return button;
    }

    private void UpdateMode(FrameLayout button, bool selected)
    {
        button.Selected = selected;
        button.Background = selected ? ui.Background(ui.Panel, 5, true) : null;
        ((ImageView)button.GetChildAt(0)!).SetColorFilter(selected ? ui.Foreground : ui.Secondary);
    }

    private void SetMode(bool grid)
    {
        if (Grid != grid)
        {
            host.Perform("setSetting", new() { ["key"] = "AssetBrowser.ViewMode", ["value"] = grid ? 1 : 0 });
        }
    }

    private void Import() => host.Perform("importImages", new()
    {
        ["folderId"] = state.Folder,
        ["copy"] = host.State["assetLibrary"].Flag("copy", true)
    });

    private void AddFolder() => Name("addFolder", "", "新建文件夹", folderId: state.Folder);

    private void ShowActions(View anchor) => ShowMenu(anchor, (menu, actions) =>
    {
        AddAction(menu, actions, "新建文件夹", AddFolder);
        if (browser.Folder(state.Folder) is { } folder)
        {
            FolderActions(menu.AddSubMenu(ui.L("文件夹操作"))!, actions, folder);
        }
        var copy = host.State["assetLibrary"].Flag("copy", true);
        AddAction(menu, actions, "将导入图片复制到工程", () => Edit("setCopy", new() { ["copy"] = !copy }))
            .SetCheckable(true)!.SetChecked(copy);
        if (host.State.Flag("projectFileAttached"))
        {
            AddAction(menu, actions, "授权工程文件夹", assetBusy ? null : () => host.Perform("authorizeDirectory"));
        }
    });

    private void FolderActions(IMenu menu, List<Action?> actions, JsonObject folder)
    {
        var id = folder.Text("id");
        AddAction(menu, actions, "改名", () => Name("renameFolder", folder.Text("name"), "改名", id));
        AddMove(menu, actions, folder, true);
        AddAction(menu, actions, "移除文件夹", () => Edit("deleteFolder", new() { ["id"] = id }));
    }

    private void AssetActions(View anchor, JsonObject? item, JsonObject image) => ShowMenu(anchor, (menu, actions) =>
    {
        Action? relink = assetBusy ? null : () => host.Perform("relinkImage", new() { ["assetId"] = image.Text("id") });
        if (item is null)
        {
            AddAction(menu, actions, "重新授权原文件", relink);
            return;
        }
        var id = item.Text("id");
        AddAction(menu, actions, "在播放头插入", () => Place(id));
        AddAction(menu, actions, "改名", () => Name("renameItem", item.Text("name"), "改名", id));
        AddMove(menu, actions, item, false);
        if (image.Flag("linked"))
        {
            AddAction(menu, actions, "重新授权原文件", relink);
        }
        Action? remove = image.Number("uses") == 0 ? () => Edit("removeItem", new() { ["id"] = id }) : null;
        AddAction(menu, actions, "移除未使用素材", remove);
    });

    private void Place(string id)
    {
        var layer = Guid.NewGuid().ToString();
        var updated = ui.Command("editAssetLibrary", new()
        {
            ["action"] = "place",
            ["id"] = id,
            ["layerId"] = layer,
            ["trackId"] = selectedTrack(),
            ["time"] = WorkbenchData.Time(Math.Max(0, host.PositionSeconds))
        });
        if (updated.Rows("sceneTracks").SelectMany(track => track.Rows("clips")).FirstOrDefault(row => row.Text("id") == layer) is { } clip)
        {
            selectClip(clip);
        }
    }

    private void AddMove(IMenu menu, List<Action?> actions, JsonObject entry, bool folder)
    {
        var targets = browser.MoveTargets(entry, folder, ui.L("根目录")).ToArray();
        if (targets.Length == 0)
        {
            return;
        }
        var destinations = menu.AddSubMenu(ui.L("移到文件夹"))!;
        foreach (var (label, id) in targets)
        {
            AddAction(destinations, actions, label, () => Edit(folder ? "moveFolder" : "moveItem",
                new() { ["id"] = entry.Text("id"), ["folderId"] = id }), translate: false);
        }
    }

    private void Name(string action, string initial, string title, string? id = null, string? folderId = null)
    {
        var project = host.State.Text("id");
        ui.Prompt(title, initial, value =>
        {
            var name = value.Trim();
            if (name.Length > 0 && host.State.Text("id") == project)
            {
                Edit(action, new() { ["id"] = id, ["folderId"] = folderId, ["name"] = name });
            }
        });
    }

    private void Edit(string action, JsonObject fields)
    {
        fields["action"] = action;
        ui.Command("editAssetLibrary", fields);
    }

    private void ShowMenu(View anchor, Action<IMenu, List<Action?>> build)
    {
        var project = host.State.Text("id");
        var popup = new PopupMenu(ui.Activity, anchor);
        var actions = new List<Action?>();
        build(popup.Menu!, actions);
        popup.MenuItemClick += (_, args) =>
        {
            var index = (args.Item?.ItemId ?? 0) - 1;
            args.Handled = index >= 0 && index < actions.Count;
            if (args.Handled && actions[index] is { } action && host.State.Text("id") == project)
            {
                ui.Run(action);
            }
        };
        popup.Show();
    }

    private IMenuItem AddAction(IMenu menu, List<Action?> actions, string title, Action? action, bool translate = true)
    {
        actions.Add(action);
        return menu.Add(0, actions.Count, 0, translate ? ui.L(title) : title)!.SetEnabled(action is not null)!;
    }
}
