# Third-party notices for Orbit

The Windows build bundles the following runtime components. Keep this folder and the three asset license files in its parent directory with distributed copies.

## Windows runtime

| Component | Copyright | Terms |
| --- | --- | --- |
| [.NET runtime 10.0.12](https://github.com/dotnet/runtime) | © .NET Foundation and Contributors, © Microsoft Corporation | [MIT](netcore-license.txt) · [Additional notices](netcore-notices.txt) |
| [ASP.NET Core runtime 10.0.12](https://github.com/dotnet/aspnetcore) | © .NET Foundation and Contributors, © Microsoft Corporation | [MIT](aspnetcore-license.txt) · [Additional notices](aspnetcore-notices.txt) |
| [Windows Desktop runtime 10.0.12](https://github.com/dotnet/windowsdesktop) | © .NET Foundation and Contributors, © Microsoft Corporation | [License](windowsdesktop-license.txt) |
| [WebView2 SDK 1.0.4402.50](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50) | © Microsoft Corporation | [License](webview2-license.txt) · [Additional notices](webview2-notices.txt) |

These texts accompany the win-x64 runtime packages. Both the main program and the library reader use .NET. The main program also uses ASP.NET Core, Windows Forms and the WebView2 SDK with the system's Evergreen WebView2 Runtime.

## Replay, performance and audio processing

| Component | Copyright | Terms |
| --- | --- | --- |
| [SharpCompress 0.50.12](https://github.com/adamhathcock/sharpcompress/tree/6dc071ecdd5ad2ae9a5c562e64260a3d590ce66f) | © 2014, 2025 Adam Hathcock | [MIT](sharpcompress-license.txt) |
| [rosu-pp-js 4.0.1](https://github.com/MaxOhn/rosu-pp-js/releases/tag/v4.0.1) | © 2021 Max | [MIT](rosu-pp-js-license.txt) |
| [OggVorbisEncoder 1.2.2](https://github.com/SteveLillis/.NET-Ogg-Vorbis-Encoder) | © 2016 Steve Lillis | [MIT](oggvorbisencoder-license.txt) |

Additional codec reference notices from the Xiph.org Foundation cover [Ogg](ogg-license.txt) and [Vorbis](vorbis-license.txt). The trainer uses the managed OggVorbisEncoder assembly.

## Local library reader

| Component | Copyright | Terms |
| --- | --- | --- |
| [Realm .NET 20.1.0](https://github.com/realm/realm-dotnet/tree/370ce596a0cf5e992b717bb199d70e55391ff2b9) | © 2025 Realm Inc. | [Apache 2.0](realm-dotnet-license.txt) |
| [Realm Core 20.1.2](https://github.com/realm/realm-core/tree/v20.1.2), included in the native Realm wrapper | Realm and MongoDB contributors | [Apache 2.0](realm-core-license.txt) · [Additional notices](realm-core-notices.txt) |
| [MongoDB.Bson 2.21.0](https://github.com/mongodb/mongo-csharp-driver/tree/5a9c3311e158910b88195f290e6d4b1b2715d2b2) | © 2010–present MongoDB Inc. | [Apache 2.0](apache-2.0.txt) · [Driver notices](mongodb-driver-notices.txt) |
| [Remotion.Linq 2.2.0](https://github.com/re-motion/Relinq/tree/v2.2.0) | © rubicon IT GmbH, www.rubicon.eu | [Apache 2.0](apache-2.0.txt) |

The additional notices supplied by upstream projects cover their broader distributions. Orbit includes only the assemblies and native wrapper used by this build.

## Icons and fonts

| Asset | Copyright | Terms |
| --- | --- | --- |
| [Lucide](https://lucide.dev/) | © 2026 Lucide Icons and Contributors, © 2013–present Cole Bemis | [ISC and MIT](../lucide-LICENSE.txt) |
| [Manrope](https://github.com/googlefonts/manrope) | © 2019 The Manrope Project Authors | [SIL Open Font License 1.1](../manrope-LICENSE.txt) |
| [Space Grotesk](https://github.com/floriankarsten/space-grotesk) | © 2020 The Space Grotesk Project Authors | [SIL Open Font License 1.1](../space-grotesk-LICENSE.txt) |
