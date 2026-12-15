# PSScriptAnalyzer settings for JanOS (used by .github/workflows/check.yml).
# Left out on purpose:
#   PSAvoidUsingWriteHost                       the installer talks to a person in a console window, in color
#   PSUseDeclaredVarsMoreThanAssignments        common.ps1 is dot-sourced: its variables are used by the other scripts
#   PSUseShouldProcessForStateChangingFunctions internal helpers; the scripts have -DryRun instead of -WhatIf
#   PSReviewUnusedParameter                     parameters used inside script blocks are not seen by the rule
@{
    Severity     = @('Error', 'Warning')
    ExcludeRules = @(
        'PSAvoidUsingWriteHost',
        'PSUseDeclaredVarsMoreThanAssignments',
        'PSUseShouldProcessForStateChangingFunctions',
        'PSReviewUnusedParameter'
    )
}
