# Third-party code

This package includes parts of [Glim](https://github.com/z3y/glim) 0.15.1 by z3y, used under the MIT license (`Glim-MIT.txt`).

- `Editor/Native/bakery_glim_preview.dll` is the unmodified `glim.dll` from Glim's official 0.15.1 release, renamed so it can't clash with an installed copy of Glim.
  SHA-256: `97a2e9a1e97e51d28da161b253052523c0976038336fb3b453a92be053ef9568`
- `Editor/TerrainMeta.shader`, `Editor/SceneImage.shader` and `Editor/LightCube.shader` are based on Glim's shaders.
- `Editor/NativeRenderer.cs`, `Editor/SceneExport.cs`, `Editor/MaterialCapture.cs` and `Editor/SceneImage.cs` are partly based on Glim's editor scripts.

Some of the shader code compiled into the DLL comes from other projects:

- Copyright 2011-2022 Blender Foundation, changes by z3y, Apache License 2.0 (`Apache-2.0.txt`) and BSD 3-Clause (`BSD-3-Clause.txt`)
