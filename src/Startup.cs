using System;
using System.Globalization;
using System.Windows.Forms;
using Microsoft.Win32;

internal interface IStartupStore
{
    string Command { get; set; }
    bool? Choice { get; set; }
}

internal sealed class UserStartupStore : IStartupStore
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "HappTrayWidget";
    private const string Settings = @"Software\HappTrayToggle";
    private const string Preference = "StartWithWindows";

    public string Command
    {
        get {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) {
                if (key == null) return null;
                return (string)key.GetValue(RunName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            }
        }
        set {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
                if (value == null) key.DeleteValue(RunName, false);
                else key.SetValue(RunName, value, RegistryValueKind.String);
            }
        }
    }

    public bool? Choice
    {
        get {
            using (var key = Registry.CurrentUser.OpenSubKey(Settings)) {
                object saved = key == null ? null : key.GetValue(Preference);
                return saved is int ? (bool?)((int)saved != 0) : null;
            }
        }
        set {
            using (var key = Registry.CurrentUser.CreateSubKey(Settings)) {
                if (value.HasValue) key.SetValue(Preference, value.Value ? 1 : 0, RegistryValueKind.DWord);
                else key.DeleteValue(Preference, false);
            }
        }
    }
}

internal sealed class Startup
{
    private readonly IStartupStore store;
    private readonly string command;
    private readonly Func<bool, bool> ask;
    private readonly Action warn;
    private bool showing;

    internal Startup(IStartupStore store, string executable, Func<bool, bool> ask, Action warn)
    {
        this.store = store;
        command = "\"" + executable + "\" /tray";
        this.ask = ask;
        this.warn = warn;
    }

    internal static Startup ForCurrentUser()
    {
        const string title = "Happ Tray Toggle";
        bool ru = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        return new Startup(new UserStartupStore(), Application.ExecutablePath,
            delegate(bool enabled) {
                string text = ru
                    ? "Запускать кнопку вместе с Windows?\n\nПодключение VPN при этом не меняется."
                    : "Start the tray switch with Windows?\n\nThis leaves your VPN connection unchanged.";
                return MessageBox.Show(text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    enabled ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            },
            delegate {
                string text = ru
                    ? "Не удалось сохранить настройку автозапуска. Кнопка продолжит работать."
                    : "Could not save your startup preference. The tray switch will keep running.";
                MessageBox.Show(text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            });
    }

    internal void FirstRun(bool interactive)
    {
        if (!interactive) return; // Windows sign-in must never prompt or change the preference.
        try {
            // Respect a previous answer, existing v1.4 registrations and changes in Windows.
            if (store.Choice.HasValue || !String.IsNullOrEmpty(store.Command)) return;
        } catch (Exception) { return; }
        Change();
    }

    internal void Change()
    {
        if (showing) return;
        showing = true;
        try {
            bool enabled = String.Equals(store.Command, command, StringComparison.OrdinalIgnoreCase);
            if (!Set(ask(enabled))) warn();
        } catch (Exception) {
            warn();
        } finally { showing = false; }
    }

    internal bool Set(bool enable)
    {
        string previous = store.Command;
        bool registered = String.Equals(previous, command, StringComparison.OrdinalIgnoreCase);
        if (!registered && !String.IsNullOrEmpty(previous)) return false;
        if (registered != enable) {
            store.Command = enable ? command : null;
            if (!String.Equals(store.Command, enable ? command : null, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        try {
            store.Choice = enable;
        } catch (Exception) {
            // Do not leave a partial change if the preference could not be saved.
            if (registered != enable) store.Command = previous;
            throw;
        }
        return true;
    }
}
