# Third-party notices

## Road Builder (CS2 mod)

Source: https://github.com/JadHajjar/RoadBuilder-CSII

Small pieces were copied or adapted, each marked with a comment at the top of the file:

- `src/Architecte.Mod/UI/types/*.d.ts`: Gameface `cs2/*` module typings. The only change is that duplicated
  `export export` keywords are collapsed.
- `src/Architecte.Mod/UI/tools/css-presence.js` and the layout of `src/Architecte.Mod/UI/webpack.config.js`
- `src/Architecte.Mod/UI/src/vanilla.tsx`: the module-registry lookup pattern from `vanillacomponentresolver.tsx`
- `src/Architecte.Mod/Systems/UI/ExtendedUISystemBase.cs`: `ExtendedUISystemBase`, `ValueBindingHelper`,
  `GenericUIWriter` and `GenericUIReader`

```
MIT License

Copyright (c) 2024 JadHajjar

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Harmony (shipped as 0Harmony.dll)

Source: https://github.com/pardeike/Harmony, NuGet package `Lib.Harmony` 2.2.2 (the version Road Builder and most
CS2 mods ship). Used unmodified at runtime for one patch (`src/Architecte.Mod/Patches/AddressNamePatch.cs`).

```
MIT License

Copyright (c) 2017 Andreas Pardeike

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## npm packages (build-time only)

The UI build uses npm packages (React, webpack, sass, TypeScript and their loaders) under their own licences,
listed in `src/Architecte.Mod/UI/package-lock.json`. React and ReactDOM are provided by the game at runtime
and are not bundled. Two small MIT packages are bundled into `Architecte.mjs`: `classnames` (Copyright (c) 2018
Jed Watson) and React's `react/jsx-runtime` (Copyright (c) Facebook, Inc. and its affiliates). Their licence
headers are kept in `Architecte.mjs.LICENSE.txt`.
