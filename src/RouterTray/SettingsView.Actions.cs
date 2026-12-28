using Microsoft.UI.Xaml;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class SettingsView
{
    private bool CanAdd()
    {
        if (_lookup.IsSearching)
        {
            Notice(UiText.TokenHttpsSearching, X.InfoBarSeverity.Informational);
            return false;
        }
        CommitEditor();
        return _session.IsDraft || Validate();
    }

    private void QuickAdd()
    {
        if (!CanAdd()) return;
        if (!_session.IsDraft)
        {
            _session.StartDraft();
            ReloadProfiles();
        }
        if (_compact) _layout.IsPaneOpen = false;
        EditName();
    }

    private void OpenWizard()
    {
        if (!CanAdd()) return;
        var draft = _session.IsDraft ? _session.Editing : null;
        if (draft != null && !RouterEndpoint.IsValidForAuthMode(draft.RouterUrl, RouterAuthMode.Password))
        {
            Notice(UiText.SettingsRouterUrlValidationMessage);
            Find<X.TextBox>("Endpoint").Focus(FocusState.Programmatic);
            return;
        }

        CommitApplication();
        try
        {
            using var wizard = FirstRunSetupForm.CreateForNewProfile(
                _owner.Xaml, _session.Settings, _logger, draft, _session.CurrentNetwork?.NetworkId);
            if (wizard.ShowDialog(_owner) == DialogResult.OK)
            {
                _session.AcceptWizard(wizard.ResultSettings);
                ProfileAdded();
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to open the router profile setup wizard.", ex);
            Notice(UiText.UnexpectedErrorMessage);
        }
    }

    private void ProfileAdded()
    {
        ReloadProfiles();
        Notice(UiText.SettingsProfileAdded, X.InfoBarSeverity.Success);
    }

    private void RemoveProfile()
    {
        if (Confirm(UiText.SettingsRemoveProfileConfirmation(DisplayName(_session.Editing))) &&
            _session.RemoveEditing())
        {
            ReloadProfiles();
        }
    }

    private void Cancel()
    {
        if (_session.IsDraft)
        {
            _session.CancelDraft();
            ReloadProfiles();
        }
        else
        {
            _owner.DialogResult = DialogResult.Cancel;
        }
    }

    private void Save()
    {
        CommitEditor();
        if (_lookup.IsSearching || !Validate()) return;
        if (_session.IsDraft)
        {
            _session.AcceptDraft();
            ProfileAdded();
            return;
        }

        CommitApplication();
        try
        {
            _session.Settings.NormalizeAndValidate();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
        {
            Notice(ex.Message);
            return;
        }
        _owner.DialogResult = DialogResult.OK;
    }

    private bool Validate()
    {
        if (_session.Validate() is not { } issue) return true;

        Navigate(-1, issue.Profile);
        Notice(issue.Message);
        if (issue.Field == nameof(RouterProfile.Name))
        {
            EditName();
        }
        else
        {
            var field = Find<X.Control>(issue.Field switch
            {
                nameof(RouterProfile.Login) => "Login",
                nameof(RouterProfile.Password) => "Password",
                nameof(RouterProfile.AccessToken) => "Token",
                _ => "Endpoint"
            });
            field.Focus(FocusState.Programmatic);
            field.StartBringIntoView();
        }
        return false;
    }
}
