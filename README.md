# Celeste on iOS

## what you'll need
- an **FNA** build of Celeste (this repo has been tested with the Steam version only, the itch.io version *should* work too)
- MacOS (if you don't have access to a MacOS machine, you can use a MacOS VM)
- XCode
- Visual Studio for Mac with the C#, .NET and Xamarin.iOS workloads
- patience

## how to build
- install the needed software mentioned above
- run `./build.sh`
- follow the instructions
- hope it works :3

these instructions might be slightly wrong or have missing information because i wrote this like 3 months ago and don't remember every detail - if you have issues feel free to open an issue :3

## installing
try to install it through Trollstore (if your iOS version is below 16.6), if cannot install Trollstore, install through Livecontainer or Sidestore or Altstore or any app that can sign & install ipa =)

## livecontainer warning
if you're using Livecontainer to install. pls turn Orientation Lock into Landscape or your game's screen may broke. by long-press the Celeste then choose Settings, Scroll down a bit and you can se the Orientation Lock, press on the dropdown next to the Orientation Lock, then choose Landscape.

## github actions
there is a manual workflow (`.github/workflows/build-ios.yml`) that can build the ipa on a `macos-26` runner and upload it as a build artifact.

because this project needs files that can't be redistributed, you have to provide them as repository secrets:
- `CELESTE_GAME_ZIP_URL` - URL to a zip of an **unmodified, FNA-based** Celeste install (must contain `Celeste.exe` and `Content/`)
- `FMOD_LIBS_ZIP_URL` - URL to a zip containing the FMOD Engine iOS 1.10.09 libraries (`libfmod_iphoneos.a` and `libfmodstudio_iphoneos.a`)

then run the **Build iOS IPA** workflow from the Actions tab (`workflow_dispatch`). the resulting `celestemeow.ipa` will be attached as an artifact.

## credits
- **@TheSpydog** for demonstrating this being possible and for developing the fnalibs-ios-builder
- **@r58Playz** for adding touch controls(!) and fixing building on newer Xcode versions
- my friends for being supportive <3
<br><sub>i might have forgotten some people here, so this list is not exhaustive!!</sub>
