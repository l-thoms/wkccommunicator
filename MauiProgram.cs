using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Handlers;
#if ANDROID
using Microsoft.Maui.LifecycleEvents;
#endif

namespace WkcCommunicator
{
    public static class MauiProgram
    {
		public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .UseMauiCommunityToolkit();

            // The widgets that paint themselves from the Android theme resources get their colours from the scheme
            // at run time: the box of a text field, the tint of a selection control, and the dialog of a picker.
            builder.ConfigureMauiHandlers(handlers =>
            {
                // The selection controls keep a mapper: MAUI tints them from their Color property, so the tint of
                // the scheme has to be written after the framework did.
                WkcCommunicator.Controls.ThemedHandlers.AttachSelectionControls(handlers);

                handlers.AddHandler<Entry, WkcCommunicator.Controls.ThemedEntryHandler>();
                handlers.AddHandler<Editor, WkcCommunicator.Controls.ThemedEditorHandler>();
                handlers.AddHandler<Switch, WkcCommunicator.Controls.ThemedSwitchHandler>();
                handlers.AddHandler<Picker, WkcCommunicator.Controls.ThemedPickerHandler>();
            });

#if DEBUG
			builder.Logging.AddDebug();
#endif

#if ANDROID
			// Showing a popup or a dialog makes Android re-resolve the window decorations, which
			// resets the explicitly set status bar color. Re-apply it whenever we come back.
			builder.ConfigureLifecycleEvents(lifecycle =>
			{
				lifecycle.AddAndroid(android => android
					.OnResume(activity => (activity as MainActivity)?.RefreshStatusBar())
					.OnPostResume(activity => (activity as MainActivity)?.RefreshStatusBar()));
			});
#endif

            return builder.Build();
        }
    }
}
