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
            base.OnCreate(savedInstanceState);

            _nightMode = IsNightMode(Resources?.Configuration);
            // A recreated activity builds a new window: the popup of the previous window is gone without
            // reporting its dismissal, so its popup lease has to be dropped here, otherwise no popup
            // could be opened again (see App.ResetPopupLease).
            App.ResetPopupLease();

            // Every dialog and popup gets its own window, and the status bar appearance is taken
            // from whichever window is on top. Their themes default to dark status bar icons, and a
            // floating popup does not dim the status bar the way a full screen dialog does, so both
            // the icon set and the darkened tone are applied here as soon as such a window exists.
            SupportFragmentManager.RegisterFragmentLifecycleCallbacks(new DialogStatusBarCallbacks(this), false);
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
                return;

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
            if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault() is MainWindow window)
                window.ApplyStatusBarColor();
        }

        /// <summary>
        /// The status bar color the app uses on its own window: the surface tone in the dark theme,
        /// the (darker) primary tone in the light theme.
        /// </summary>
        internal AColor StatusBarBaseColor()
        {
            // var night = (Resources?.Configuration?.UiMode & Android.Content.Res.UiMode.NightMask)
            //     == Android.Content.Res.UiMode.NightYes;
            var colorResource = Resource.Color.colorSurface;
            return new AColor(AndroidX.Core.Content.ContextCompat.GetColor(this, colorResource));
        }

        /// <summary>
        /// Intercepts the back key of a popup window and closes the popup with its transition instead of
        /// letting the window dismiss itself in a single frame. Returning <c>false</c> keeps the ordinary
        /// behaviour of every other dialog.
        /// </summary>
        sealed class PopupBackKeyListener : Java.Lang.Object, Android.Content.IDialogInterfaceOnKeyListener
        {
            public bool OnKey(Android.Content.IDialogInterface? dialog, Android.Views.Keycode keyCode, Android.Views.KeyEvent? keyEvent)
            {
                // A dialog dismisses itself on the key up event, and the tracking that it needs is started
                // on the key down event, so consuming the down event is enough to take the key over.
                if (keyCode != Android.Views.Keycode.Back || keyEvent is null || keyEvent.Action != Android.Views.KeyEventActions.Down)
                    return false;

                return App.ClosePopupFromGesture();
            }
        }

        sealed class DialogStatusBarCallbacks : FragmentManager.FragmentLifecycleCallbacks
        {
            readonly MainActivity _activity;

            public DialogStatusBarCallbacks(MainActivity activity) => _activity = activity;

            public override void OnFragmentStarted(FragmentManager fm, Fragment f) => Apply(f);

            public override void OnFragmentResumed(FragmentManager fm, Fragment f) => Apply(f);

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
                dialogFragment.Dialog.SetOnKeyListener(new PopupBackKeyListener());

                // A full screen dialog already dims the status bar through its own dim layer, but a
                // floating popup's dim stops below it. Painting the dimmed tone here gives both the
                // same darkened status bar.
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
