using System.Globalization;
using System.Resources;

namespace RouterTray;

internal static class UiText
{
    private static readonly ResourceManager ResourceManager =
        new("RouterTray.Resources.Strings", typeof(UiText).Assembly);

    public static string AppName => Get(nameof(AppName));
    public static string AppConfigLoadFailedMessage => Get(nameof(AppConfigLoadFailedMessage));
    public static string AppConfigRecoveredMessage => Get(nameof(AppConfigRecoveredMessage));

    public static string TrayInterface => Get(nameof(TrayInterface));
    public static string TrayPolicy => Get(nameof(TrayPolicy));
    public static string TrayPcPolicy => Get(nameof(TrayPcPolicy));
    public static string TrayDevices => Get(nameof(TrayDevices));
    public static string TrayPin => Get(nameof(TrayPin));
    public static string TrayAllDevices => Get(nameof(TrayAllDevices));
    public static string TrayUnpin => Get(nameof(TrayUnpin));
    public static string TrayPinHintTitle => Get(nameof(TrayPinHintTitle));
    public static string TrayPinHintText => Get(nameof(TrayPinHintText));
    public static string TraySearchDevices => Get(nameof(TraySearchDevices));
    public static string TrayDevicesEmpty => Get(nameof(TrayDevicesEmpty));
    public static string TrayDevicesFailed => Get(nameof(TrayDevicesFailed));
    public static string TrayDeviceMissing => Get(nameof(TrayDeviceMissing));
    public static string TrayDeviceBlocked => Get(nameof(TrayDeviceBlocked));
    public static string TrayRetry => Get(nameof(TrayRetry));
    public static string TrayBack => Get(nameof(TrayBack));
    public static string TrayPolicyUnknown => Get(nameof(TrayPolicyUnknown));
    public static string TrayDevicePolicyFailed => Get(nameof(TrayDevicePolicyFailed));
    public static string TrayPinFailed => Get(nameof(TrayPinFailed));
    public static string TrayNoMatches => Get(nameof(TrayNoMatches));
    public static string TrayRefresh => Get(nameof(TrayRefresh));
    public static string TrayApplying => Get(nameof(TrayApplying));
    public static string MenuInterfaces => Get(nameof(MenuInterfaces));
    public static string MenuProfiles => Get(nameof(MenuProfiles));
    public static string MenuPolicies => Get(nameof(MenuPolicies));
    public static string MenuSettings => Get(nameof(MenuSettings));
    public static string MenuAbout => Get(nameof(MenuAbout));
    public static string MenuExit => Get(nameof(MenuExit));
    public static string Loading => Get(nameof(Loading));

    public static string InterfacesNone => Get(nameof(InterfacesNone));
    public static string InterfacesAutomatic => Get(nameof(InterfacesAutomatic));
    public static string InterfacesLoadFailedMenu => Get(nameof(InterfacesLoadFailedMenu));
    public static string InterfacesLoadFailedMessage => Get(nameof(InterfacesLoadFailedMessage));

    public static string ProfilesAutomatic => Get(nameof(ProfilesAutomatic));
    public static string ProfilesManual => Get(nameof(ProfilesManual));
    public static string ProfilesNoneActive => Get(nameof(ProfilesNoneActive));

    public static string PoliciesNone => Get(nameof(PoliciesNone));
    public static string PoliciesLoadFailedMenu => Get(nameof(PoliciesLoadFailedMenu));

    public static string PolicyDefaultDisplay => Get(nameof(PolicyDefaultDisplay));
    public static string PolicyTitle => Get(nameof(PolicyTitle));

    public static string SettingsTitle => Get(nameof(SettingsTitle));
    public static string SettingsProfiles => Get(nameof(SettingsProfiles));
    public static string SettingsWizard => Get(nameof(SettingsWizard));
    public static string SettingsWizardHint => Get(nameof(SettingsWizardHint));
    public static string SettingsQuickAdd => Get(nameof(SettingsQuickAdd));
    public static string SettingsQuickAddHint => Get(nameof(SettingsQuickAddHint));
    public static string SettingsOpenWizard => Get(nameof(SettingsOpenWizard));
    public static string SettingsNewProfile => Get(nameof(SettingsNewProfile));
    public static string SettingsDraft => Get(nameof(SettingsDraft));
    public static string SettingsAdd => Get(nameof(SettingsAdd));
    public static string SettingsNoBinding => Get(nameof(SettingsNoBinding));
    public static string SettingsNetworks => Get(nameof(SettingsNetworks));
    public static string SettingsCurrent => Get(nameof(SettingsCurrent));
    public static string SettingsDetach => Get(nameof(SettingsDetach));
    public static string SettingsRename => Get(nameof(SettingsRename));
    public static string SettingsMore => Get(nameof(SettingsMore));
    public static string SettingsAutoStartHint => Get(nameof(SettingsAutoStartHint));
    public static string SettingsShowDevicesInTray => Get(nameof(SettingsShowDevicesInTray));
    public static string SettingsShowDevicesInTrayHint => Get(nameof(SettingsShowDevicesInTrayHint));
    public static string SettingsAutoProfile => Get(nameof(SettingsAutoProfile));
    public static string SettingsAutoProfileHint => Get(nameof(SettingsAutoProfileHint));
    public static string SettingsUpdateOptions => Get(nameof(SettingsUpdateOptions));
    public static string SettingsChannelHint => Get(nameof(SettingsChannelHint));
    public static string SettingsDiscardDraft => Get(nameof(SettingsDiscardDraft));
    public static string SettingsProfileAdded => Get(nameof(SettingsProfileAdded));
    public static string SettingsProfilesTab => Get(nameof(SettingsProfilesTab));
    public static string SettingsApplicationTab => Get(nameof(SettingsApplicationTab));
    public static string SettingsUpdatesTab => Get(nameof(SettingsUpdatesTab));
    public static string SettingsProfile => Get(nameof(SettingsProfile));
    public static string SettingsProfileName => Get(nameof(SettingsProfileName));
    public static string SettingsProfileAdd => Get(nameof(SettingsProfileAdd));
    public static string SettingsProfileRemove => Get(nameof(SettingsProfileRemove));
    public static string SettingsUnnamedProfile => Get(nameof(SettingsUnnamedProfile));
    public static string SettingsConnectionSection => Get(nameof(SettingsConnectionSection));
    public static string SettingsAuthenticationSection => Get(nameof(SettingsAuthenticationSection));
    public static string SettingsProfileNetworks => Get(nameof(SettingsProfileNetworks));
    public static string SettingsCurrentNetworkUnavailable => Get(nameof(SettingsCurrentNetworkUnavailable));
    public static string SettingsBindCurrentNetwork => Get(nameof(SettingsBindCurrentNetwork));
    public static string SettingsRemoveNetwork => Get(nameof(SettingsRemoveNetwork));
    public static string SettingsAutomaticProfileSelection => Get(nameof(SettingsAutomaticProfileSelection));
    public static string SettingsProfileNameValidationMessage => Get(nameof(SettingsProfileNameValidationMessage));
    public static string SettingsProfileDuplicateNameMessage => Get(nameof(SettingsProfileDuplicateNameMessage));
    public static string SettingsCannotRemoveLastProfileMessage => Get(nameof(SettingsCannotRemoveLastProfileMessage));
    public static string SettingsRouterUrl => Get(nameof(SettingsRouterUrl));
    public static string SettingsRouterUrlHint => Get(nameof(SettingsRouterUrlHint));
    public static string TokenHttpsRequiredMessage => Get(nameof(TokenHttpsRequiredMessage));
    public static string TokenHttpsSearching => Get(nameof(TokenHttpsSearching));
    public static string TokenHttpsFound(string address) => Format("TokenHttpsFoundFormat", address);
    public static string TokenHttpsNotFound(string? service) => service is null
        ? Get("TokenHttpsNotFoundMessage")
        : Format("TokenHttpsNotFoundFormat", service);
    public static string TokenHttpsCheckFailedMessage => Get(nameof(TokenHttpsCheckFailedMessage));
    public static string TokenHttpsConfigure => Get(nameof(TokenHttpsConfigure));
    public static string TokenHttpsRetry => Get(nameof(TokenHttpsRetry));
    public static string SettingsRouterUrlValidationMessage => Get(nameof(SettingsRouterUrlValidationMessage));
    public static string SettingsAuthMode => Get(nameof(SettingsAuthMode));
    public static string SettingsAuthModePassword => Get(nameof(SettingsAuthModePassword));
    public static string SettingsAuthModeAccessToken => Get(nameof(SettingsAuthModeAccessToken));
    public static string SettingsLogin => Get(nameof(SettingsLogin));
    public static string SettingsPassword => Get(nameof(SettingsPassword));
    public static string SettingsShowPassword => Get(nameof(SettingsShowPassword));
    public static string SettingsAccessToken => Get(nameof(SettingsAccessToken));
    public static string SettingsShowAccessToken => Get(nameof(SettingsShowAccessToken));
    public static string SettingsAutoStart => Get(nameof(SettingsAutoStart));
    public static string SettingsCheckForUpdates => Get(nameof(SettingsCheckForUpdates));
    public static string SettingsCheckForUpdatesNow => Get(nameof(SettingsCheckForUpdatesNow));
    public static string SettingsUpdateChannel => Get(nameof(SettingsUpdateChannel));
    public static string SettingsUpdateChannelStable => Get(nameof(SettingsUpdateChannelStable));
    public static string SettingsUpdateChannelPreview => Get(nameof(SettingsUpdateChannelPreview));
    public static string SettingsUpdateScheduleDescription => Get(nameof(SettingsUpdateScheduleDescription));
    public static string SettingsStoreUpdatesDescription => Get(nameof(SettingsStoreUpdatesDescription));
    public static string SettingsUpdateCheckInProgress => Get(nameof(SettingsUpdateCheckInProgress));
    public static string SettingsUpdateUpToDate => Get(nameof(SettingsUpdateUpToDate));
    public static string SettingsUpdateReady => Get(nameof(SettingsUpdateReady));
    public static string SettingsUpdateCheckUnavailable => Get(nameof(SettingsUpdateCheckUnavailable));
    public static string SettingsUpdateCheckFailed => Get(nameof(SettingsUpdateCheckFailed));
    public static string SettingsSave => Get(nameof(SettingsSave));
    public static string SettingsCancel => Get(nameof(SettingsCancel));
    public static string SettingsValidationMessage => Get(nameof(SettingsValidationMessage));
    public static string SettingsAccessTokenValidationMessage => Get(nameof(SettingsAccessTokenValidationMessage));
    public static string SettingsSaveFailedMessage => Get(nameof(SettingsSaveFailedMessage));

    public static string SetupTitle => Get(nameof(SetupTitle));
    public static string SetupAddProfileTitle => Get(nameof(SetupAddProfileTitle));
    public static string SetupSidebarCaption => Get(nameof(SetupSidebarCaption));
    public static string SetupAddProfileSidebarCaption => Get(nameof(SetupAddProfileSidebarCaption));
    public static string SetupStepWelcome => Get(nameof(SetupStepWelcome));
    public static string SetupStepRouter => Get(nameof(SetupStepRouter));
    public static string SetupStepFinish => Get(nameof(SetupStepFinish));
    public static string SetupWelcomeTitle => Get(nameof(SetupWelcomeTitle));
    public static string SetupWelcomeSubtitle => Get(nameof(SetupWelcomeSubtitle));
    public static string SetupAddProfileWelcomeTitle => Get(nameof(SetupAddProfileWelcomeTitle));
    public static string SetupAddProfileWelcomeSubtitle => Get(nameof(SetupAddProfileWelcomeSubtitle));
    public static string SetupWelcomeDetecting => Get(nameof(SetupWelcomeDetecting));
    public static string SetupWelcomeConnection => Get(nameof(SetupWelcomeConnection));
    public static string SetupWelcomeWifi => Get(nameof(SetupWelcomeWifi));
    public static string SetupWelcomeSearching => Get(nameof(SetupWelcomeSearching));
    public static string SetupWelcomeBrands => Get(nameof(SetupWelcomeBrands));
    public static string SetupWelcomeMissing => Get(nameof(SetupWelcomeMissing));
    public static string SetupWelcomeTrayTitle => Get(nameof(SetupWelcomeTrayTitle));
    public static string SetupWelcomeTrayInstruction => Get(nameof(SetupWelcomeTrayInstruction));
    public static string SetupWelcomeWizardHint => Get(nameof(SetupWelcomeWizardHint));
    public static string SetupWelcomePreview => Get(nameof(SetupWelcomePreview));
    public static string SetupWelcomePreviewDescription => Get(nameof(SetupWelcomePreviewDescription));
    public static string SetupWelcomeDirect => Get(nameof(SetupWelcomeDirect));
    public static string SetupWelcomeWork => Get(nameof(SetupWelcomeWork));
    public static string SetupWelcomeFamily => Get(nameof(SetupWelcomeFamily));
    public static string SetupRouterTitle => Get(nameof(SetupRouterTitle));
    public static string SetupRouterSubtitle => Get(nameof(SetupRouterSubtitle));
    public static string SetupDefaultProfileName => Get(nameof(SetupDefaultProfileName));
    public static string SetupFindAutomatically => Get(nameof(SetupFindAutomatically));
    public static string SetupEditRouter => Get(nameof(SetupEditRouter));
    public static string SetupAddressDone => Get(nameof(SetupAddressDone));
    public static string SetupRouterAddressChanged => Get(nameof(SetupRouterAddressChanged));
    public static string SetupAutomaticAddress => Get(nameof(SetupAutomaticAddress));
    public static string SetupLocalAddress => Get(nameof(SetupLocalAddress));
    public static string SetupTokenAddress => Get(nameof(SetupTokenAddress));
    public static string SetupRouterFound => Get(nameof(SetupRouterFound));
    public static string SetupGatewayFound => Get(nameof(SetupGatewayFound));
    public static string SetupGatewayHint => Get(nameof(SetupGatewayHint));
    public static string SetupTokenAddressHint => Get(nameof(SetupTokenAddressHint));
    public static string SetupPasswordWithoutHttps => Get(nameof(SetupPasswordWithoutHttps));
    public static string SetupDetectingNetwork => Get(nameof(SetupDetectingNetwork));
    public static string SetupRouterNotDetected => Get(nameof(SetupRouterNotDetected));
    public static string SetupManualAddress => Get(nameof(SetupManualAddress));
    public static string SetupManualAddressDescription => Get(nameof(SetupManualAddressDescription));
    public static string SetupBindCurrentNetwork => Get(nameof(SetupBindCurrentNetwork));
    public static string SetupNetworkUnavailable => Get(nameof(SetupNetworkUnavailable));
    public static string SetupCredentialsInstruction => Get(nameof(SetupCredentialsInstruction));
    public static string SetupPasswordMethodDescription => Get(nameof(SetupPasswordMethodDescription));
    public static string SetupTokenMethodDescription => Get(nameof(SetupTokenMethodDescription));
    public static string SetupOpenRouter => Get(nameof(SetupOpenRouter));
    public static string SetupTokenChoiceHint => Get(nameof(SetupTokenChoiceHint));
    public static string SetupWebPasswordHint => Get(nameof(SetupWebPasswordHint));
    public static string SetupCredentialsTitle => Get(nameof(SetupCredentialsTitle));
    public static string SetupPasswordStored => Get(nameof(SetupPasswordStored));
    public static string SetupTokenStored => Get(nameof(SetupTokenStored));
    public static string SetupPaste => Get(nameof(SetupPaste));
    public static string SetupTokenLabel => Get(nameof(SetupTokenLabel));
    public static string SetupCreateToken => Get(nameof(SetupCreateToken));
    public static string SetupCreateUser => Get(nameof(SetupCreateUser));
    public static string SetupHttpsFound => Get(nameof(SetupHttpsFound));
    public static string SetupHttpsConfirm => Get(nameof(SetupHttpsConfirm));
    public static string SetupHttpsMissing => Get(nameof(SetupHttpsMissing));
    public static string SetupHttpsRegister => Get(nameof(SetupHttpsRegister));
    public static string SetupHttpsRetryHint => Get(nameof(SetupHttpsRetryHint));
    public static string SetupTokenPending => Get(nameof(SetupTokenPending));
    public static string SetupHttpsManualHint => Get(nameof(SetupHttpsManualHint));
    public static string SetupDeviceTitle => Get(nameof(SetupDeviceTitle));
    public static string SetupDeviceSubtitle => Get(nameof(SetupDeviceSubtitle));
    public static string SetupDeviceCurrentTitle => Get(nameof(SetupDeviceCurrentTitle));
    public static string SetupDeviceNetwork => Get(nameof(SetupDeviceNetwork));
    public static string SetupDeviceConnection => Get(nameof(SetupDeviceConnection));
    public static string SetupDeviceAdapter => Get(nameof(SetupDeviceAdapter));
    public static string SetupDeviceMacAddress => Get(nameof(SetupDeviceMacAddress));
    public static string SetupDeviceMacHelpTitle => Get(nameof(SetupDeviceMacHelpTitle));
    public static string SetupDeviceUnavailable => Get(nameof(SetupDeviceUnavailable));
    public static string SetupTemporaryMacTitle => Get(nameof(SetupTemporaryMacTitle));
    public static string SetupTemporaryMacWarning => Get(nameof(SetupTemporaryMacWarning));
    public static string SetupTemporaryMacWifi => Get(nameof(SetupTemporaryMacWifi));
    public static string SetupTemporaryMacReconnect => Get(nameof(SetupTemporaryMacReconnect));
    public static string SetupTemporaryMacWired => Get(nameof(SetupTemporaryMacWired));
    public static string SetupTemporaryMacAcknowledge => Get(nameof(SetupTemporaryMacAcknowledge));
    public static string SetupOpenWifiSettings => Get(nameof(SetupOpenWifiSettings));
    public static string SetupDeviceRegistrationTitle => Get(nameof(SetupDeviceRegistrationTitle));
    public static string SetupDeviceRegistrationDescription => Get(nameof(SetupDeviceRegistrationDescription));
    public static string SetupDeviceName => Get(nameof(SetupDeviceName));
    public static string SetupDeviceNameHint => Get(nameof(SetupDeviceNameHint));
    public static string SetupDeviceNotChecked => Get(nameof(SetupDeviceNotChecked));
    public static string SetupCheckingDevice => Get(nameof(SetupCheckingDevice));
    public static string SetupDeviceRegisteredNoName => Get(nameof(SetupDeviceRegisteredNoName));
    public static string SetupDeviceRegisteredStatus => Get(nameof(SetupDeviceRegisteredStatus));
    public static string SetupDeviceNotRegistered => Get(nameof(SetupDeviceNotRegistered));
    public static string SetupRegisterDevice => Get(nameof(SetupRegisterDevice));
    public static string SetupRegisteringDeviceShort => Get(nameof(SetupRegisteringDeviceShort));
    public static string SetupRegisteringDevice => Get(nameof(SetupRegisteringDevice));
    public static string SetupRecheckDevice => Get(nameof(SetupRecheckDevice));
    public static string SetupDeviceRegistrationRequired => Get(nameof(SetupDeviceRegistrationRequired));
    public static string SetupTemporaryMacConfirmationRequired => Get(nameof(SetupTemporaryMacConfirmationRequired));
    public static string SetupDeviceNameRequired => Get(nameof(SetupDeviceNameRequired));
    public static string SetupDeviceNoMac => Get(nameof(SetupDeviceNoMac));
    public static string SetupDeviceRegistrationFailed => Get(nameof(SetupDeviceRegistrationFailed));
    public static string SetupReviewTitle => Get(nameof(SetupReviewTitle));
    public static string SetupReviewDeviceTitle => Get(nameof(SetupReviewDeviceTitle));
    public static string SetupReviewPoliciesTitle => Get(nameof(SetupReviewPoliciesTitle));
    public static string SetupReviewPoliciesPending => Get(nameof(SetupReviewPoliciesPending));
    public static string SetupReviewProfile => Get(nameof(SetupReviewProfile));
    public static string SetupReviewProfileDetails => Get(nameof(SetupReviewProfileDetails));
    public static string SetupReviewResults => Get(nameof(SetupReviewResults));
    public static string SetupReviewAddress => Get(nameof(SetupReviewAddress));
    public static string SetupReviewLogin => Get(nameof(SetupReviewLogin));
    public static string SetupReviewAutoSelect => Get(nameof(SetupReviewAutoSelect));
    public static string SetupReviewConnected => Get(nameof(SetupReviewConnected));
    public static string SetupReviewHint => Get(nameof(SetupReviewHint));
    public static string SetupReviewNoPolicies => Get(nameof(SetupReviewNoPolicies));
    public static string SetupReviewCreatePolicies => Get(nameof(SetupReviewCreatePolicies));
    public static string SetupReviewTimeout => Get(nameof(SetupReviewTimeout));
    public static string SetupReviewError => Get(nameof(SetupReviewError));
    public static string SetupReviewLater => Get(nameof(SetupReviewLater));
    public static string SetupSummaryAuthentication => Get(nameof(SetupSummaryAuthentication));
    public static string SetupSummaryDevice => Get(nameof(SetupSummaryDevice));
    public static string SetupAutomaticAddressUnavailable => Get(nameof(SetupAutomaticAddressUnavailable));
    public static string SetupNetworkNotBound => Get(nameof(SetupNetworkNotBound));
    public static string SetupConnectionCheckDescription => Get(nameof(SetupConnectionCheckDescription));
    public static string SetupTestingConnection => Get(nameof(SetupTestingConnection));
    public static string SetupConnectionNoEndpoint => Get(nameof(SetupConnectionNoEndpoint));
    public static string SetupConnectionAuthFailed(KeeneticAuthException error) =>
        error.RequiresHttps ? TokenHttpsRequiredMessage : Get(nameof(SetupConnectionAuthFailed));
    public static string SetupConnectionUnreachable => Get(nameof(SetupConnectionUnreachable));
    public static string SetupConnectionTimeout => Get(nameof(SetupConnectionTimeout));
    public static string SetupConnectionApiFailed => Get(nameof(SetupConnectionApiFailed));
    public static string SetupTrayHint => Get(nameof(SetupTrayHint));
    public static string SetupBack => Get(nameof(SetupBack));
    public static string SetupNext => Get(nameof(SetupNext));
    public static string SetupFinish => Get(nameof(SetupFinish));
    public static string SetupAddProfileFinish => Get(nameof(SetupAddProfileFinish));
    public static string SetupCancel => Get(nameof(SetupCancel));
    public static string SetupCancelConfirmation => Get(nameof(SetupCancelConfirmation));
    public static string SetupAddProfileCancelConfirmation =>
        Get(nameof(SetupAddProfileCancelConfirmation));

    public static string AboutTitle => Get(nameof(AboutTitle));
    public static string AboutVersionFormat => Get(nameof(AboutVersionFormat));
    public static string AboutDescription => Get(nameof(AboutDescription));
    public static string AboutOk => Get(nameof(AboutOk));
    public static string AboutLicenseText => Get(nameof(AboutLicenseText));
    public static string AboutLicenseUrl => Get(nameof(AboutLicenseUrl));
    public static string AboutWebsiteText => Get(nameof(AboutWebsiteText));
    public static string AboutWebsiteUrl => Get(nameof(AboutWebsiteUrl));
    public static string AboutCopyright => Get(nameof(AboutCopyright));
    public static string AboutPrivacyPolicy => Get(nameof(AboutPrivacyPolicy));

    public static string AuthFailedMessage(KeeneticAuthException error) =>
        error.RequiresHttps ? TokenHttpsRequiredMessage : Get(nameof(AuthFailedMessage));
    public static string RequestTimeoutMessage => Get(nameof(RequestTimeoutMessage));
    public static string RouterUnreachableMessage => Get(nameof(RouterUnreachableMessage));
    public static string RouterEndpointUnavailableMessage => Get(nameof(RouterEndpointUnavailableMessage));
    public static string RouterProfileUnavailableMessage => Get(nameof(RouterProfileUnavailableMessage));
    public static string RouterApiErrorMessage => Get(nameof(RouterApiErrorMessage));
    public static string UnexpectedErrorMessage => Get(nameof(UnexpectedErrorMessage));

    public static string AutoStartEnabledMessage => Get(nameof(AutoStartEnabledMessage));
    public static string AutoStartDisabledMessage => Get(nameof(AutoStartDisabledMessage));
    public static string AutoStartFailedMessage => Get(nameof(AutoStartFailedMessage));

    public static string AboutVersion(string version)
    {
        return string.Format(
            CultureInfo.CurrentUICulture,
            AboutVersionFormat,
            version);
    }

    public static string ProfilesActive(string profileName) =>
        Format("ProfilesActiveFormat", profileName);

    public static string SettingsCurrentNetwork(string networkName) =>
        Format("SettingsCurrentNetworkFormat", networkName);

    public static string SettingsBind(string network) =>
        Format("SettingsBindFormat", network);

    public static string SettingsBoundTo(string name) =>
        Format("SettingsBoundToFormat", name);

    public static string SettingsNewProfileName(int number) =>
        Format("SettingsNewProfileNameFormat", number);

    public static string SettingsProfileValidation(string profileName, string message) =>
        Format("SettingsProfileValidationFormat", profileName, message);

    public static string SettingsRemoveProfileConfirmation(string profileName) =>
        Format("SettingsRemoveProfileConfirmationFormat", profileName);

    public static string SettingsMoveNetworkConfirmation(string profileName) =>
        Format("SettingsMoveNetworkConfirmationFormat", profileName);

    public static string SetupRouterDetected(string model) =>
        Format("SetupRouterDetectedFormat", model);

    public static string SetupProgress(int currentStep, int stepCount) =>
        Format("SetupProgressFormat", currentStep, stepCount);

    public static string SetupReviewNetwork(string name) =>
        Format("SetupReviewNetworkFormat", name);

    public static string SetupReviewCheckNetwork(string name) =>
        Format("SetupReviewCheckNetworkFormat", name);

    public static string SetupReviewPolicies(int count)
    {
        var key = "SetupReviewPoliciesFormat";
        if (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" &&
            count % 100 is not (>= 11 and <= 14))
        {
            key = (count % 10) switch
            {
                1 => "SetupReviewPoliciesOneFormat",
                2 or 3 or 4 => "SetupReviewPoliciesFewFormat",
                _ => key
            };
        }

        return Format(key, count);
    }

    public static string SetupDeviceRegistered(string deviceName) =>
        Format("SetupDeviceRegisteredFormat", deviceName);

    private static string Format(string key, params object[] arguments)
    {
        return string.Format(CultureInfo.CurrentUICulture, Get(key), arguments);
    }

    private static string Get(string key)
    {
        return ResourceManager.GetString(key, CultureInfo.CurrentUICulture) ?? key;
    }
}
