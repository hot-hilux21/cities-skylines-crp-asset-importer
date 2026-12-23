# CRP Converter

Extract meshes, textures and materials from Cities: Skylines `.crp` asset packages and export them as self-contained 3D files that import cleanly into Blender, Unity, Unreal, Godot or any other glTF/OBJ consumer.

This is the continuation of [cities-skylines-crp-asset-importer](https://github.com/hot-hilux21/cities-skylines-crp-asset-importer).

## Download

Grab the single-file Windows executable from the [latest release](https://github.com/hot-hilux21/cities-skylines-crp-asset-importer/releases/latest) (`CRPConverter.exe`). It is self-contained - no .NET runtime needed.

## Features

- **Mesh extraction** from the Unity-serialized mesh blobs inside `.crp` files (positions, UVs, normals, tangents, index buffer).
- **Texture extraction**: embedded DDS images are decoded (BC1/DXT1, BC2/DXT3, BC3/DXT5, BC5/ATI2 and uncompressed RGB/RGBA) and written as PNG. Embedded PNGs are passed through untouched.
- **Material linking**: materials are matched to meshes through the CRP object graph (`GameObject -> MeshFilter/MeshRenderer`), and textures are matched to materials by their asset checksums.
- **GLB export (recommended)**: one self-contained binary glTF per mesh with the material and every texture embedded (base color, normal, metallic/roughness, occlusion, emissive, alpha). glTF importers build the full node graph automatically.
- **OBJ + MTL export**: mesh, MTL and all texture maps as sidecar PNG files.
- **Avalonia UI** (cross-platform, dark theme): drag and drop, category and per-asset selection, output folder picker, progress, log and texture thumbnails.
- No external image libraries - DDS decoding and PNG encoding are implemented in the core.

## Requirements

- **Prebuilt release:** Windows x64, nothing else to install.
- **From source:** .NET 8 SDK. The UI runs on Windows, Linux or macOS.

## Build

```bash
dotnet build CRPConverter.sln -c Release
dotnet run --project src/CRPConverter.GUI -c Release
```

Publish a single self-contained executable:

```bash
dotnet publish src/CRPConverter.GUI/CRPConverter.GUI.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=None -p:DebugSymbols=false -o publish
```

A ready-made single executable (no .NET runtime required) is committed at `dist/CRPConverter.exe`.

## Usage

1. Drop a `.crp` file on the window (or click the drop zone).
2. Pick an output folder.
3. Choose what to extract: meshes, textures, materials, other raw assets - or open **Choose individual assets** to deselect specific entries.
4. Choose a format: **GLB** (recommended), **OBJ + MTL**, or both.
5. Convert.

You can also start it with a file: `CRPConverter.exe "path\to\asset.crp"`.

## Output

```
<OutputFolder>/<AssetName>/
├── models/
│   ├── <AssetName>_mesh_000_<MeshName>.glb   # mesh + material + embedded textures
│   ├── <AssetName>_mesh_000_<MeshName>.obj   # when OBJ is selected
│   ├── <AssetName>_mesh_000_<MeshName>.mtl
│   └── <AssetName>_mesh_000_<MeshName>_<Map>.png
├── textures/
│   └── <Usage>_<TextureName>.png             # every extracted texture
└── raw/
    └── ...                                  # unparsed assets, optional
```

Import the **GLB** into Blender/Unity/Unreal/Godot and the material arrives with its image texture nodes already connected. Meshes are named after the Unity mesh (`Box001`, LOD names, etc.).

## Material mapping

| CRP property | Meaning | Exported as |
|---|---|---|
| `_MainTex` / Diffuse | albedo | base color |
| `_XYSMap` | normal XY + specular | normal map (+ metallic/roughness when the spec channel varies) |
| `_ACIMap` | alpha/color/illumination | emissive (skipped when entirely black) |
| `_APMap` | alpha | alpha (merged into base color) |
| `_AOMap` | ambient occlusion | occlusion |
| `_SpecMap` | specular | metallic/roughness |
| `_EmissionMap` | emissive | emissive |

## CLI harness

The test project doubles as a command line tool:

```bash
dotnet run --project test -- inspect <file.crp> [--dump <dir>]
dotnet run --project test -- convert <file.crp> <outputDir> [glb|obj|both]
dotnet run --project test -- textures <file.crp> <outputDir>
dotnet run --project test -- selftest
```

## Known limitations

- The mesh parser targets the CRP layout used by Cities: Skylines 1 assets. Unsupported variants are written to `raw/` instead of being silently dropped.
- BC7 and other exotic DDS formats are not decoded yet; the original `.dds` is preserved.
- FBX is not written; GLB covers the same use cases with embedded PBR materials.
- Texture semantic detection is based on the material property names used by the game shaders.

## License

Provided as-is for use with Cities: Skylines assets.
