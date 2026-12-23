# Sourced by the zsh build, package and checkpoint scripts.
is_devices_version() {
    local number='(0|[1-9][0-9]*)'
    local pattern="^${number}\\.${number}\\.${number}$"
    [[ "$1" =~ "$pattern" ]]
}

is_devices_build() {
    [[ "$1" =~ '^[1-9][0-9]{0,4}$' ]] && (( $1 <= 65534 ))
}

is_devices_checkpoint() {
    if [[ "$1" == Build-* ]]; then
        is_devices_build "${1#Build-}"
    else
        is_devices_version "$1" || [[ "$1" =~ '^2\.0\.0-preview\.[1-7]$' ]] ||
            [[ "$1" =~ '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-(alpha|beta|rc)\.[1-9][0-9]*$' ]]
    fi
}

devices_identity() {
    is_devices_version "$prefix" && is_devices_build "$buildNumber" || return 1
    case "$channel" in
        Dev)
            checkpoint="Build-$buildNumber"
            if [[ -n "${alphaNumber:-}" ]]; then
                [[ "$alphaNumber" =~ '^[1-9][0-9]*$' && "$version" == "$prefix-alpha.$alphaNumber" ]] || return 1
                displayVersion="$version"
            else
                [[ "$version" == "$prefix-dev.$buildNumber" ]] || return 1
                displayVersion="开发版 · Build $buildNumber"
            fi ;;
        Release)
            [[ "$version" == "$prefix" ]] || return 1
            checkpoint="$version"
            displayVersion="$version" ;;
        *) return 1 ;;
    esac
}

load_devices_version() {
    local project=Devices/Core/Core.csproj
    prefix=$(dotnet msbuild "$project" -nologo -getProperty:VersionPrefix) || return 1
    version=$(dotnet msbuild "$project" -nologo -getProperty:Version) || return 1
    buildNumber=$(dotnet msbuild "$project" -nologo -getProperty:DualDeskBuild) || return 1
    channel=$(dotnet msbuild "$project" -nologo -getProperty:DualDeskChannel) || return 1
    alphaNumber=$(dotnet msbuild "$project" -nologo -getProperty:DualDeskAlpha) || return 1
    if ! devices_identity; then
        print -u2 "Invalid Devices version: $channel $version (build $buildNumber)"
        return 1
    fi
}
