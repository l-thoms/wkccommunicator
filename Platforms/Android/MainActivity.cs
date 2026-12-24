using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using Microsoft.Maui;
using Microsoft.Maui.Platform;
using WkcCommunicator.Utils.Ui;
using WkcCommunicator.Platforms.Android;
using AndroidX.Fragment.App;
using AColor = Android.Graphics.Color;
using DialogFragment = AndroidX.Fragment.App.DialogFragment;
using Fragment = AndroidX.Fragment.App.Fragment;
using FragmentManager = AndroidX.Fragment.App.FragmentManager;

namespace WkcCommunicator
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        protected override void OnCreate(Bundle? savedInstanceState)
        {
            // The splash theme only covers the launch screen; the app itself runs on the Material 3
            // theme, which is what makes the Shell tab bar the native Material 3 bottom navigation
            // and gives the Material widgets the Material 3 color roles they ask for.
            SetTheme(Resource.Style.AppTheme_NoActionBar);

            // The page of the window is built by the application, not restored by Android: the fragments of
            // a previous shell would be restored against a layout that no longer has their container.
            base.OnCreate(null);

            _nightMode = IsNightMode(Resources?.Configuration);
            // A recreated activity builds a new window: the popup of the previous window is gone without
            // reporting its dismissal, so its popup lease has to be dropped here, otherwise no popup
            // could be opened again (see App.ResetPopupLease).
            App.ResetPopupLease();
            // The chrome repaints itself while a scheme fades; the bars follow through the same event.
            AppColors.Changed += OnColorsChanged;

            // A popup cannot be used once the app left the foreground (its window belongs to the old
            // activity), so it is dropped instead of coming back as a dead layer over the page.
            _ = WkcCommunicator.Utils.Ui.PopupPresenter.DismissForBackgroundAsync();

            // Every dialog and popup gets its own window, and the status bar appearance is taken
            // from whichever window is on top. Their themes default to dark status bar icons, and a
            // floating popup does not dim the status bar the way a full screen dialog does, so both
            // the icon set and the darkened tone are applied here as soon as such a window exists.
            SupportFragmentManager.RegisterFragmentLifecycleCallbacks(new DialogStatusBarCallbacks(this), false);

            // Use one inset model in full-screen and multi-window modes. The content draws behind the transparent
            // bar and RootPage receives the current window inset through StatusBarSpacer. Letting Android fit the
            // content only in a small window makes the title bar alternate between two different top offsets when
            // a split window is resized or moved between the top and bottom half.
            WindowCompat.SetDecorFitsSystemWindows(Window, false);
            Window?.SetStatusBarColor(AColor.Transparent);
            Window?.DecorView?.Post(() => ApplyStatusBarBand());
        }

        // The band of the status bar, drawn by the platform on the window (see StatusBarBandView).
        private StatusBarBandView? _statusBand;
        private DecorSizeListener? _decorSize;
        private int _bandRailWidth = -1;
        private bool? _fitsSystemWindows;

        internal void ApplyStatusBarBand(float? dim = null)
        {
            if (Window?.DecorView is not Android.Views.ViewGroup decor)
                return;

            // Layout, theme and rotation callbacks repeat the band. They must keep the dim of a popup that is
            // still on screen: resetting it to 1 here made the status bar flash back to its undimmed tone.
            float factor = dim ?? 1f - NativePopupDialog.CurrentStatusBarDim;

            // The band follows the insets of this window. In a split or freeform window the inset can be zero,
            // which is valid and means that the system status bar is outside this window's content bounds.
            // Android 15+ owns edge-to-edge unconditionally. The freeform fitting workaround is only for the
            // pre-35 path where MIUI controls whether the decor reserves its window decoration.
            bool freeform = !OperatingSystem.IsAndroidVersionAtLeast(35) && IsLikelyFreeformWindow(decor);
            if (!OperatingSystem.IsAndroidVersionAtLeast(35) && _fitsSystemWindows != freeform)
            {
                // MIUI freeform windows reserve their caption/status area at the decor level. Keeping edge-to-edge
                // there makes the shell title start inside that area, while split-screen windows need the shared
                // inset model below. Switch only when the actual window shape changes.
                WindowCompat.SetDecorFitsSystemWindows(Window, freeform);
                _fitsSystemWindows = freeform;
                ViewCompat.RequestApplyInsets(decor);
                decor.RequestLayout();

                if (!freeform)
                {
                    // The first traversal after leaving a freeform window can still expose the old zero inset.
                    // Requesting it again after the decor has switched fitting modes prevents the title from
                    // staying shifted until the user scrolls and causes another layout.
                    decor.Post(() =>
                    {
                        ViewCompat.RequestApplyInsets(decor);
                        ApplyStatusBarBand();
                    });
                }
            }

            if (freeform)
            {
                // This is the behaviour that kept MIUI freeform windows aligned before the split-screen fix.
                // The system owns the top decoration of a freeform window, so let it fit the decor and do not add
                // a second MAUI spacer on top of that reserved area.
                WindowCompat.SetDecorFitsSystemWindows(Window, true);
                _fitsSystemWindows = true;

                if (_statusBand is { } hiddenInFreeform)
                    hiddenInFreeform.Visibility = Android.Views.ViewStates.Gone;

                RootPage.Current?.SetStatusBarInset(0);

                return;
            }

            int height = StatusBarInset(decor, out _);

            if (_decorSize is null)
            {
                _decorSize = new DecorSizeListener(this);
                decor.AddOnLayoutChangeListener(_decorSize);
            }

            if (height <= 0)
            {
                if (_statusBand is { } hidden)
                    hidden.Visibility = Android.Views.ViewStates.Gone;

                RootPage.Current?.SetStatusBarInset(0);

                return;
            }

            if (_statusBand is { } shown)
                shown.Visibility = Android.Views.ViewStates.Visible;

            bool wide = decor.Width > decor.Height;
            float density = Resources?.DisplayMetrics?.Density ?? 1;
            int railWidth = wide ? (int)(80 * density) : 0;

            bool night = AppColors.IsDarkMode;
            var rail = AppColors.SurfaceContainer(night).ToPlatform();
            var rest = AppColors.Surface(night).ToPlatform();

            if (_statusBand is null)
            {
                _statusBand = new StatusBarBandView(this);
                var parameters = new Android.Widget.FrameLayout.LayoutParams(
                    Android.Views.ViewGroup.LayoutParams.MatchParent, height)
                {
                    Gravity = Android.Views.GravityFlags.Top,
                };

                decor.AddView(_statusBand, parameters);
                _statusBand.BringToFront();
            }
            else if (_statusBand.LayoutParameters is { } parameters && parameters.Height != height)
            {
                parameters.Height = height;
                _statusBand.LayoutParameters = parameters;
            }

            _bandRailWidth = railWidth;
            _statusBand.SetBand(railWidth, rail, rest, factor);
            // A dialog window can make the platform add or reorder children of this decor. Keep the band above
            // them whenever it is repainted, not only when it is first created.
            _statusBand.BringToFront();
        }

        /// <summary>
        /// The height the window itself reserves for the status bar, in pixels. It is read from the insets of the
        /// window rather than from android.resource, because a freeform window can have no bar of its own.
        /// </summary>
        private int StatusBarInset(Android.Views.View decor, out int navigationBar)
        {
            navigationBar = 0;

            if (decor.RootWindowInsets is { } insets)
            {
                navigationBar = insets.SystemWindowInsetBottom;
                if (OperatingSystem.IsAndroidVersionAtLeast(30))
                {
                    int bars = Android.Views.WindowInsets.Type.StatusBars()
                        | Android.Views.WindowInsets.Type.CaptionBar();
                    return insets.GetInsets(bars).Top;
                }

                return insets.SystemWindowInsetTop;
            }

            // Before the first layout there are no insets yet: the resource is the best guess then.
            int identifier = Resources?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
            return identifier > 0 ? (Resources?.GetDimensionPixelSize(identifier) ?? 0) : 0;
        }

        private bool IsLikelyFreeformWindow(Android.Views.View decor)
        {
            // On MIUI the public window metrics can describe the scaled app surface instead of the freeform
            // container. Configuration.ToString still carries the framework windowing mode and is the closest
            // equivalent to the pre-split fix behaviour without relying on hidden Android APIs.
            string configuration = Resources?.Configuration?.ToString() ?? string.Empty;
            if (configuration.Contains("freeform", StringComparison.OrdinalIgnoreCase))
                return true;
            if (configuration.Contains("split-screen", StringComparison.OrdinalIgnoreCase)
                || configuration.Contains("splitscreen", StringComparison.OrdinalIgnoreCase))
                return false;

            if (OperatingSystem.IsAndroidVersionAtLeast(30) && WindowManager is { } manager)
            {
                try
                {
                    var current = manager.CurrentWindowMetrics.Bounds;
                    var maximum = manager.MaximumWindowMetrics.Bounds;
                    if (maximum.Width() > 0 && maximum.Height() > 0
                        && (current.Width() != maximum.Width() || current.Height() != maximum.Height()))
                    {
                        // Window metrics are based on the display, unlike DisplayMetrics on some MIUI builds,
                        // which are rewritten to the current freeform window size.
                        return current.Width() < maximum.Width() * 0.85f
                            && current.Height() < maximum.Height() * 0.85f;
                    }

                    // MIUI may return the current freeform bounds for both metrics. The default display's real
                    // metrics remain physical display bounds and provide a reliable fallback for that case.
                    if (manager.DefaultDisplay is { } display)
                    {
                        var physical = new Android.Util.DisplayMetrics();
                        display.GetRealMetrics(physical);
                        if (physical.WidthPixels > 0 && physical.HeightPixels > 0)
                            return decor.Width < physical.WidthPixels * 0.85f
                                && decor.Height < physical.HeightPixels * 0.85f;
                    }
                }
                catch
                {
                    // Fall back to the decor/display comparison on vendors that do not expose metrics reliably.
                }
            }

            if (!IsInMultiWindowMode)
                return false;

            int displayWidth = Resources?.DisplayMetrics?.WidthPixels ?? 0;
            int displayHeight = Resources?.DisplayMetrics?.HeightPixels ?? 0;
            if (displayWidth <= 0 || displayHeight <= 0 || decor.Width <= 0 || decor.Height <= 0)
                return false;

            // Split-screen keeps one display dimension essentially full size. A freeform window is reduced in
            // both dimensions. This avoids treating the lower split pane as a freeform window merely because its
            // top status-bar inset is zero.
            return decor.Width < displayWidth * 0.85f && decor.Height < displayHeight * 0.85f;
        }

        /// <summary>
        /// Reserves the bar of the status bar for the page on the versions that let the content run under it.
        ///
        /// Only the top is reserved: the bottom stays with the content, so the tab bar reaches the edge of the
        /// screen and the gesture bar of the system is drawn over it, the way the Material bottom navigation
        /// does it. The padding is only written when it changes, because writing it lays the page out again.
        /// </summary>
        private void ApplyContentInsets(Android.Views.View decor)
        {
            if (decor is not Android.Views.ViewGroup group || group.ChildCount == 0)
                return;

            if (group.GetChildAt(0) is not { } content)
                return;

            int top = StatusBarInset(decor, out _);

            if (content.PaddingTop == top && content.PaddingBottom == 0)
                return;

            content.SetPadding(content.PaddingLeft, top, content.PaddingRight, 0);
        }

        /// <summary>
        /// Follows the shape of the window: the band of the rail is refreshed once the window has actually
        /// been laid out again, because right after a rotation the window still reports its old size.
        /// </summary>
        private sealed class DecorSizeListener : Java.Lang.Object, Android.Views.View.IOnLayoutChangeListener
        {
            private readonly MainActivity _activity;

            public DecorSizeListener(MainActivity activity) => _activity = activity;

            public void OnLayoutChange(
                Android.Views.View v,
                int left,
                int top,
                int right,
                int bottom,
                int oldLeft,
                int oldTop,
                int oldRight,
                int oldBottom)
            {
                int width = right - left;
                int height = bottom - top;
                if (width <= 0 || height <= 0)
                    return;

                // The insets change with the shape of the window as well (a freeform window has none), so the
                // page is refreshed on every layout.
                _activity.ApplyStatusBarBand();
            }
        }
        // Whether the theme was dark when the activity was created, to notice a later theme switch.
        private bool _nightMode;

        /// <summary>
        /// Rebuilds the activity when the system switches between light and dark mode while the app runs.
        ///
        /// The Material widgets (the Shell tab bar and its active indicator among them) resolve their
        /// colours from the theme when they are created, so a live switch leaves those colours stale. The
        /// activity declares that it handles the ui mode change itself (see the ConfigurationChanges of
        /// the Activity attribute), so Android does not recreate it; doing that here re-resolves every
        /// resource with the new qualifiers, as a rotation would have done natively.
        /// </summary>
        public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);

            bool night = IsNightMode(newConfig);
            if (night == _nightMode)
            {
                // A plain rotation: the band follows the new shape of the window.
                Window?.DecorView?.Post(() =>
                {
                    ApplyStatusBarBand();
                    // The window decorations are re-resolved on rotation: restore the icon set too, with the
                    // light icons of a popup that is still dimming the bar.
                    RepaintWindowStatusBar();
                });
                return;
            }

            _nightMode = night;

            // The window is not recreated for a light/dark switch: the views follow the theme dictionaries,
            // the colours are faded to the new mode, and the bars are repainted here.
            Window?.DecorView?.Post(() =>
            {
                AppColors.RefreshForSystemTheme();
                ApplyStatusBarBand();
                RepaintWindowStatusBar();
            });
        }

        public override void OnMultiWindowModeChanged(bool isInMultiWindowMode)
        {
            base.OnMultiWindowModeChanged(isInMultiWindowMode);

            // The status-bar inset can change without a configuration change when a split window is moved
            // between the top and bottom half. Re-read it after the next traversal so the title bar follows the
            // actual bounds of this window.
            Window?.DecorView?.Post(() =>
            {
                ViewCompat.RequestApplyInsets(Window.DecorView);
                ApplyStatusBarBand();
                RepaintWindowStatusBar();
            });
        }

        private void OnColorsChanged(object? sender, EventArgs e)
        {
            bool inFront = RootPage.Current is { } root && AppColors.IsActivePage(root);

            if (!inFront)
            {
                try
                {
                    inFront = ReferenceEquals(Microsoft.Maui.ApplicationModel.Platform.CurrentActivity, this);
                }
                catch
                {
                    // No activity yet: nothing to repaint.
                }
            }

            if (!inFront)
                return;

            Window?.DecorView?.Post(() =>
            {
                ApplyStatusBarBand();
                RepaintWindowStatusBar();
            });
        }
        /// <summary>Repaints the status bar of the MAUI window with the colours that are on screen.</summary>
        private static void RepaintWindowStatusBar()
        {
            if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault() is MainWindow window)
                window.ApplyStatusBarColor();
        }

        private static bool IsNightMode(Android.Content.Res.Configuration? configuration) =>
            (configuration?.UiMode & Android.Content.Res.UiMode.NightMask) == Android.Content.Res.UiMode.NightYes;

        /// <summary>
        /// Re-applies the status bar color of the running window. Called on every resume because
        /// popups and dialogs make Android re-resolve the window decorations.
        /// </summary>
        /// <summary>
        /// A popup cannot stay on screen while the app is in the background: Android dismisses its window
        /// and it never reports a dismissal, which would keep the popup lease and block every later popup.
        /// </summary>
        protected override void OnDestroy()
        {
            AppColors.Changed -= OnColorsChanged;
            base.OnDestroy();
        }
        protected override void OnPause()
        {
            base.OnPause();
            App.ResetPopupLease();
        }


        internal void RefreshStatusBar()
        {
            // The main page comes back to the front: its colours are brought to the target without a fade (they
            // may have gone ahead while the preference page covered it), and its chrome repaints once.
            RootPage.Current?.OnActivityResumed();

            // A popup of the previous window cannot be used after the activity comes back.
            _ = WkcCommunicator.Utils.Ui.PopupPresenter.DismissForBackgroundAsync();

            if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault() is MainWindow window)
                window.ApplyStatusBarColor();
        }
        internal AColor StatusBarBaseColor()
        {
            bool night = AppColors.IsDarkMode;
            return AppColors.Surface(night).ToPlatform();
        }

        sealed class DialogStatusBarCallbacks : FragmentManager.FragmentLifecycleCallbacks
        {
            readonly MainActivity _activity;

            public DialogStatusBarCallbacks(MainActivity activity) => _activity = activity;

            public override void OnFragmentStarted(FragmentManager fm, Fragment f) => Apply(f);

            public override void OnFragmentResumed(FragmentManager fm, Fragment f) => Apply(f);

            public override void OnFragmentViewDestroyed(FragmentManager fm, Fragment f)
            {
                base.OnFragmentViewDestroyed(fm, f);

                if (f is not DialogFragment)
                    return;

                // A dialog dims the bar while it is on screen; once it is gone the band takes its own colours
                // again, and the bar goes back to being transparent.
                // Only the versions that draw behind the bar own that band; the band itself stays as it is,
                // because laying the page out again here is what shows up as a jolt at the end of the closing
                // animation.
                if (OperatingSystem.IsAndroidVersionAtLeast(35))
                    _activity.Window?.SetStatusBarColor(AColor.Transparent);
            }

            public override void OnFragmentViewCreated(FragmentManager fm, Fragment f, Android.Views.View v, Bundle? savedInstanceState) => Apply(f);

            void Apply(Fragment fragment)
            {
                if (fragment is not DialogFragment dialogFragment || dialogFragment.Dialog?.Window is not { } window)
                    return;

                // The app's own status bar follows the theme (dark icons on the light surface),
                // but every dialog darkens the status bar behind it, so they all switch to the
                // light icon set. Without this a floating popup keeps the dark icons of the
                // activity theme and they disappear into the darkened bar.
                WindowCompat.GetInsetsController(window, window.DecorView).AppearanceLightStatusBars = false;

                // The window of a popup dismisses itself on the back key in a single frame. Taking the
                // key over lets the popup collapse with the transition its own buttons use; other
                // dialogs are unaffected, because the listener only answers while a popup is open.


                // A full screen dialog already dims the status bar through its own dim layer, but a floating
                // popup's dim stops below it. Painting the dimmed tone here gives both the same darkened bar.
                var baseColor = _activity.StatusBarBaseColor();
                var factor = 1f - (window.Attributes?.DimAmount ?? 0f);
                if (factor > 0.95f || factor <= 0f)
                    factor = 0.7f;

                window.SetStatusBarColor(AColor.Argb(
                    255,
                    (int)(baseColor.R * factor),
                    (int)(baseColor.G * factor),
                    (int)(baseColor.B * factor)));
            }
        }
    }
}
