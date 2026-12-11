using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using Microsoft.Maui;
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

            // A popup cannot be used once the app left the foreground (its window belongs to the old
            // activity), so it is dropped instead of coming back as a dead layer over the page.
            _ = WkcCommunicator.Utils.Ui.PopupPresenter.DismissForBackgroundAsync();

            // Every dialog and popup gets its own window, and the status bar appearance is taken
            // from whichever window is on top. Their themes default to dark status bar icons, and a
            // floating popup does not dim the status bar the way a full screen dialog does, so both
            // the icon set and the darkened tone are applied here as soon as such a window exists.
            SupportFragmentManager.RegisterFragmentLifecycleCallbacks(new DialogStatusBarCallbacks(this), false);

            // Android 15 and later let the app draw behind the bar: there the band of the platform supplies its
            // colours and the bar itself stays transparent. Older versions paint the bar in a single tone that
            // the popup fades through the colour of the window (see NativePopupDialog), so no band is used.
            if (OperatingSystem.IsAndroidVersionAtLeast(35))
            {
                Window?.SetStatusBarColor(AColor.Transparent);
                Window?.DecorView?.Post(() => ApplyStatusBarBand());
            }
        }

        // The band of the status bar, drawn by the platform on the window (see StatusBarBandView).
        private StatusBarBandView? _statusBand;
        private DecorSizeListener? _decorSize;
        private int _bandRailWidth = -1;

        internal void ApplyStatusBarBand(float dim = 1f)
        {
            // Before Android 15 the bar is painted in one tone by the window itself and the page starts below
            // it, so a band of its own would sit in the wrong place and hide the fade of a popup.
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
                if (_statusBand is { } older)
                    older.Visibility = Android.Views.ViewStates.Gone;

                return;
            }

            if (Window?.DecorView is not Android.Views.ViewGroup decor)
                return;

            int statusBar = Resources?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
            int height = statusBar > 0 ? (Resources?.GetDimensionPixelSize(statusBar) ?? 0) : 0;
            if (height <= 0)
                return;

            if (_decorSize is null)
            {
                _decorSize = new DecorSizeListener(this);
                decor.AddOnLayoutChangeListener(_decorSize);
            }

            bool wide = decor.Width > decor.Height;
            float density = Resources?.DisplayMetrics?.Density ?? 1;
            int railWidth = wide ? (int)(80 * density) : 0;

            var rail = new AColor(AndroidX.Core.Content.ContextCompat.GetColor(this, Resource.Color.colorSurfaceContainer));
            var rest = new AColor(AndroidX.Core.Content.ContextCompat.GetColor(this, Resource.Color.colorSurface));

            if (_statusBand is null)
            {
                _statusBand = new StatusBarBandView(this);
                var parameters = new Android.Widget.FrameLayout.LayoutParams(
                    Android.Views.ViewGroup.LayoutParams.MatchParent, height)
                {
                    Gravity = Android.Views.GravityFlags.Top,
                };

                decor.AddView(_statusBand, parameters);
            }
            else if (_statusBand.LayoutParameters is { } parameters && parameters.Height != height)
            {
                parameters.Height = height;
                _statusBand.LayoutParameters = parameters;
            }

            _bandRailWidth = railWidth;
            _statusBand.SetBand(railWidth, rail, rest, dim);
            _statusBand.BringToFront();

            // The dim of a popup is a translucent layer of its own and has to stay above the band.
            _popupStatusBarScrim?.BringToFront();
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

                float density = _activity.Resources?.DisplayMetrics?.Density ?? 1;
                int desired = width > height ? (int)(80 * density) : 0;
                if (desired == _activity._bandRailWidth)
                    return;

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
                Window?.DecorView?.Post(() => ApplyStatusBarBand());
                return;
            }

            _nightMode = night;

            Recreate();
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
        protected override void OnPause()
        {
            base.OnPause();
            App.ResetPopupLease();
        }


        internal void RefreshStatusBar()
        {
            // A popup of the previous window cannot be used after the activity comes back.
            _ = WkcCommunicator.Utils.Ui.PopupPresenter.DismissForBackgroundAsync();

            if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault() is MainWindow window)
                window.ApplyStatusBarColor();
        }

        /// <summary>
        /// The status bar color the app uses on its own window: the surface tone in the dark theme,
        /// the (darker) primary tone in the light theme.
        /// </summary>
        private Android.Views.View? _popupStatusBarScrim;

        /// <summary>
        /// Dims the area of the status bar with the tone of the popup. Android 15 and later ignore the colour of
        /// the bar and let the app draw behind it, so the dim of the popup cannot reach it through the window;
        /// this translucent view covers that band instead.
        /// </summary>
        internal void SetPopupStatusBarDim(float dim)
        {
            // Below Android 15 the bar is painted with the tone of the dim; a band of its own over that
            // would dim the bar twice and make it darker than the popup.
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
                if (_popupStatusBarScrim is { } existing)
                    existing.Alpha = 0f;

                return;
            }

            try
            {
                if (Window?.DecorView is not Android.Views.ViewGroup decor)
                    return;

                float alpha = Math.Clamp(dim, 0f, 1f);

                if (_popupStatusBarScrim is null)
                {
                    var scrim = new Android.Views.View(this);
                    scrim.SetBackgroundColor(AColor.Black);
                    scrim.Clickable = false;
                    scrim.Focusable = false;
                    scrim.Alpha = 0f;

                    if (decor is Android.Widget.FrameLayout frame)
                    {
                        frame.AddView(scrim, new Android.Widget.FrameLayout.LayoutParams(
                            Android.Views.ViewGroup.LayoutParams.MatchParent, 0)
                        {
                            Gravity = Android.Views.GravityFlags.Top,
                        });
                    }
                    else
                    {
                        decor.AddView(scrim);
                    }

                    _popupStatusBarScrim = scrim;
                }

                int height = Resources?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
                int pixels = height > 0 ? (Resources?.GetDimensionPixelSize(height) ?? 0) : 0;

                if (_popupStatusBarScrim.LayoutParameters is { } parameters && parameters.Height != pixels)
                {
                    parameters.Height = pixels;
                    _popupStatusBarScrim.RequestLayout();
                }

                _popupStatusBarScrim.Alpha = alpha;
                _popupStatusBarScrim.BringToFront();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Dimming the status bar area failed: {ex.Message}");
            }
        }

        internal AColor StatusBarBaseColor()
        {
            // var night = (Resources?.Configuration?.UiMode & Android.Content.Res.UiMode.NightMask)
            //     == Android.Content.Res.UiMode.NightYes;
            var colorResource = Resource.Color.colorSurface;
            return new AColor(AndroidX.Core.Content.ContextCompat.GetColor(this, colorResource));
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
                // Only the versions that draw behind the bar own that band; older ones paint it themselves.
                if (OperatingSystem.IsAndroidVersionAtLeast(35))
                    _activity.Window?.SetStatusBarColor(AColor.Transparent);

                _activity.ApplyStatusBarBand();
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
