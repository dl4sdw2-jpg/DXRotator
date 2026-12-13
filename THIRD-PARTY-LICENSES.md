# Third-Party Licenses

DX Rotator Control uses the following third-party software components and imagery.

## 1. NAudio.Core

- **Version:** 2.2.1
- **Author:** Mark Heath and contributors
- **License:** MIT License
- **Purpose:** Wave file reading, volume control and sample format conversion for the voice keyer.
- **NuGet:** https://www.nuget.org/packages/NAudio.Core/2.2.1
- **Source:** https://github.com/naudio/NAudio

Copyright (c) Mark Heath and contributors.

## 2. NAudio.WinMM

- **Version:** 2.2.1
- **Author:** Mark Heath and contributors
- **License:** MIT License
- **Purpose:** Playback through the Windows waveOut API and enumeration of the available output devices.
- **NuGet:** https://www.nuget.org/packages/NAudio.WinMM/2.2.1
- **Source:** https://github.com/naudio/NAudio

Copyright (c) Mark Heath and contributors.

## 3. Microsoft.Win32.Registry

- **Version:** 4.7.0
- **Author:** .NET Foundation and Contributors
- **License:** MIT License
- **Purpose:** Registry access; required by NAudio.
- **NuGet:** https://www.nuget.org/packages/Microsoft.Win32.Registry/4.7.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) .NET Foundation and Contributors.

## 4. System.Security.AccessControl

- **Version:** 4.7.0
- **Author:** .NET Foundation and Contributors
- **License:** MIT License
- **Purpose:** Access control primitives; required by NAudio.
- **NuGet:** https://www.nuget.org/packages/System.Security.AccessControl/4.7.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) .NET Foundation and Contributors.

## 5. System.Security.Principal.Windows

- **Version:** 4.7.0
- **Author:** .NET Foundation and Contributors
- **License:** MIT License
- **Purpose:** Windows identity and principal handling; required by NAudio.
- **NuGet:** https://www.nuget.org/packages/System.Security.Principal.Windows/4.7.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) .NET Foundation and Contributors.

## 6. Microsoft .NET Framework

- **Version:** 4.8.1
- **Developer:** Microsoft Corporation
- **Purpose:** Application framework and runtime.
- **License:** Microsoft Software License Terms
- **Information:** https://dotnet.microsoft.com/en-us/download/dotnet-framework/net481

.NET Framework is not distributed as part of this repository.

## 7. NASA Blue Marble and Black Marble imagery

- **Files:** `day.jpg` and `night.jpg`
- **Source:** NASA Visible Earth, Blue Marble collection (day) and NASA Earth Observatory, Black Marble (night)
- **Status:** Public domain
- **Purpose:** Background world map of the main window.
- **Image processing:** Both files were generated from the public domain NASA images. They were scaled to 1024 x 512 pixels in equirectangular projection and slightly adjusted in brightness and contrast for better legibility. The map geometry is unchanged.

The NASA images are works of the U.S. federal government and are therefore in the public domain. They are not subject to copyright and may be used freely. NASA does not endorse this software. The images are not covered by the GPL-3.0 license of DX Rotator Control; they remain public domain.

---

## License Compliance

All third-party components retain their respective copyrights and license conditions.

When redistributing binaries containing these components, the applicable copyright notices, license conditions and disclaimers must be retained.

The DX Rotator Control source code is distributed separately. No precompiled application binaries are provided.
