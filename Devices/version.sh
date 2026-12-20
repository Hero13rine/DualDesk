# Sourced by the zsh build, package and checkpoint scripts.
is_devices_version() {
    local number='(0|[1-9][0-9]*)'
    local pattern="^${number}\\.${number}\\.${number}(-(alpha|beta|rc)\\.[1-9][0-9]*)?$"
    [[ "$1" =~ "$pattern" ]]
}

is_devices_checkpoint() {
    is_devices_version "$1" || [[ "$1" =~ '^2\.0\.0-preview\.[1-7]$' ]]
}

load_devices_version() {
    version=$(dotnet msbuild Devices/Core/Core.csproj -nologo -getProperty:Version) || return 1
    buildNumber=$(dotnet msbuild Devices/Core/Core.csproj -nologo -getProperty:DualDeskBuild) || return 1
    if ! is_devices_version "$version" || [[ ! "$buildNumber" =~ '^[1-9][0-9]{0,4}$' ]] || (( buildNumber > 65534 )); then
        print -u2 "Invalid Devices version or build number: $version ($buildNumber)"
        return 1
    fi
}
