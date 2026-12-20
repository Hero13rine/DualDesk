# Sourced by both macOS builds. Never fall back if a configured key is missing.
signingIdentity=${DUALDESK_SIGN_IDENTITY--}
if [[ -z ${DUALDESK_SIGN_IDENTITY+x} && -e .git ]]; then
    signingIdentity=$(git config --local --get dualdesk.macSigningIdentity) || {
        if (( $? != 1 )); then
            print -u2 'Cannot read local signing configuration.'
            exit 1
        fi
        signingIdentity=-
    }
fi
if [[ $signingIdentity != - && ! $signingIdentity =~ '^[[:xdigit:]]{40}$' ]]; then
    print -u2 'Expected a 40-digit signing certificate fingerprint or - for ad hoc signing.'
    exit 1
fi
