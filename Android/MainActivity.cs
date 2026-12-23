using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

/// <summary>Hosts an independent subtitle workbench for an Android document task.</summary>
[Activity(Label = "AegiNext", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
        ConfigChanges.KeyboardHidden | ConfigChanges.UiMode | ConfigChanges.ScreenLayout,
    WindowSoftInputMode = SoftInput.AdjustResize)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = "content", DataMimeType = "application/vnd.aeginext.project")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = "content", DataHost = "*", DataPathPattern = @".*\.aeginext", DataMimeType = "*/*")]
public sealed class MainActivity : Activity
{
    private WorkbenchHost? host;
    private WorkbenchScreen? screen;

    private bool dark;
    private bool recreating;
    private bool IsDark(int theme) => theme == 2 || theme == 0 &&
        (Resources!.Configuration!.UiMode & UiMode.NightMask) == UiMode.NightYes;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        var savedTheme = GetSharedPreferences("appearance", FileCreationMode.Private)!.GetInt("theme", 0);
        dark = IsDark(savedTheme);
        SetTheme(Resources!.GetIdentifier(dark ? "WorkbenchDark" : "WorkbenchLight", "style", PackageName));
        base.OnCreate(savedInstanceState);
        host = new(this, savedInstanceState);
        screen = new(this, host);
        host.CommitSubtitleDrafts = screen.FlushSubtitleDrafts;
        host.EnsureSpeechDraftsCommitted = screen.EnsureSpeechDraftsCommitted;
        SetContentView(screen.Root);
        UpdateAppearance();
        host.Changed += UpdateAppearance;
        screen.Render();
        if (savedInstanceState?.GetString("workbench.settingsPage") is { } settingsPage)
        {
            screen.Root.Post(() => screen?.Settings.Restore(settingsPage));
        }
    }

    private void UpdateAppearance()
    {
        if (host == null || recreating)
        {
            return;
        }
        var mode = (int)host.Settings.Number("Theme", 0);
        GetSharedPreferences("appearance", FileCreationMode.Private)!.Edit()!.PutInt("theme", mode)!.Apply();
        var desired = IsDark(mode);
        if (dark != desired)
        {
            recreating = true;
            Window!.DecorView.Post(Recreate);
            return;
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            const int lightSystemBars = 8 | 16;
            Window!.InsetsController?.SetSystemBarsAppearance(dark ? 0 : lightSystemBars, lightSystemBars);
        }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        UpdateAppearance();
        screen?.RequestRender();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        host?.OnActivityResult(requestCode, resultCode, data);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        host?.OnNewIntent(intent);
    }

    protected override void OnPause()
    {
        screen?.FlushSubtitleDrafts();
        host?.OnPause();
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        VideoJobStore.ResumeQueued(this);
    }

    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        if (level >= TrimMemory.RunningLow)
        {
            host?.ReleaseIdleKoumori();
        }
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        host?.OnSaveInstanceState(outState);
        outState.PutString("workbench.settingsPage", screen?.Settings.VisiblePage);
        base.OnSaveInstanceState(outState);
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e?.Action == KeyEventActions.Down && e.RepeatCount == 0 && screen?.HandleKey(e) == true)
        {
            return true;
        }
        return base.DispatchKeyEvent(e);
    }

    protected override void OnDestroy()
    {
        if (host != null)
        {
            host.Changed -= UpdateAppearance;
        }
        screen?.Dispose();
        host?.Dispose();
        base.OnDestroy();
    }
}
