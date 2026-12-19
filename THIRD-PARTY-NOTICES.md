# Third-party notices

Garmin Media Sync itself is licensed under the MIT License (see [LICENSE](LICENSE)).
The release archive also contains the following third-party components.

## TagLibSharp 2.3.0

- Copyright: Brian Nickel, Gabriel Burt, Stephen Shaw, and contributors
- License: GNU Lesser General Public License, version 2.1 only (LGPL-2.1-only)
- Project: https://github.com/mono/taglib-sharp
- Corresponding source: https://github.com/mono/taglib-sharp/tree/TaglibSharp-2.3.0.0
- License text: [LICENSES/LGPL-2.1.txt](LICENSES/LGPL-2.1.txt)

TagLibSharp is used unmodified. The release places `TagLibSharp.dll` next to
`GarminMediaSync.exe` so that the library can be replaced with a compatible
build. The release also includes the upstream source archive as the asset
`TagLibSharp-2.3.0.0-source.zip`. Garmin Media Sync's own source, needed to
relink it with a modified TagLibSharp, is available at
https://github.com/tonbiattack/garmin-media-sync.

## MediaDevices 2.0.0

- Copyright (c) 2017 - 2023 Ralf Beckers
- License: MIT
- Project: https://github.com/Bassman2/MediaDevices
- License text: [LICENSES/MediaDevices-MIT.txt](LICENSES/MediaDevices-MIT.txt)

## CommunityToolkit.Mvvm 8.4.0

- Copyright: .NET Foundation and Contributors
- License: MIT
- Project: https://github.com/CommunityToolkit/dotnet
- License text: [LICENSES/CommunityToolkit.Mvvm-MIT.md](LICENSES/CommunityToolkit.Mvvm-MIT.md)

## .NET 10 runtime

The release is self-contained and includes the .NET runtime.

- Copyright: .NET Foundation and Contributors
- License: MIT
- License text: [LICENSES/dotnet-runtime-LICENSE.txt](LICENSES/dotnet-runtime-LICENSE.txt)
- Third-party notices: [LICENSES/dotnet-ThirdPartyNotices.txt](LICENSES/dotnet-ThirdPartyNotices.txt)
- Project: https://github.com/dotnet/runtime
