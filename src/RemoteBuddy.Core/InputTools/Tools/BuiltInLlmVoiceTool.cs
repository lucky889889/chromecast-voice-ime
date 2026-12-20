// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Localization;
using RemoteBuddy.Core.Models;

namespace RemoteBuddy.Core.InputTools.Tools;

public sealed class BuiltInLlmVoiceTool : VoiceInputToolDefinition
{
    public override TargetInputTool Tool => TargetInputTool.BuiltInLlmVoice;
    public override string DisplayNameKey => "Integrations_BuiltInLlm_Title";
    public override string CardDescriptionKey => "Integrations_BuiltInLlm_Desc";
    public override string CardSummaryKey => "Integrations_BuiltInLlm_Summary";
    public override bool IsFullWidthCard => true;
    public override string DefaultShortcut => "F24";
    public override VoiceTriggerMode DefaultTriggerMode => VoiceTriggerMode.HoldToTalk;
    public override bool AllowExternalTranscriptionConfirmation => true;

    public override VoiceInputToolSetupSteps BuildSetupSteps(VoiceTriggerMode triggerMode) => new(
        AppLocalization.Get("Onboarding_Setup_BuiltInLlm_1"),
        AppLocalization.Get("Onboarding_Setup_BuiltInLlm_2"),
        AppLocalization.Get("Onboarding_Setup_BuiltInLlm_3"),
        AppLocalization.Get("Onboarding_Setup_BuiltInLlm_4"));
}
