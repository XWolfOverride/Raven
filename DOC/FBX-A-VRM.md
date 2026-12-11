# fbx2vrm: de FBX a VRM sin Blender

`tools/Fbx2Vrm` convierte un modelo **FBX binario** con esqueleto humanoide en un `.vrm` (VRM 1.0) que Raven carga tal cual.
Es una herramienta propia, sin dependencias (C# / .NET, sin Blender, Unity ni librerías de terceros).

```
dotnet run --project tools/Fbx2Vrm -c Release -- modelo.fbx Models/Avatar.vrm [opciones]
```

| Opción | Efecto |
|---|---|
| `--armature <nombre>` | Objeto armadura. Por defecto, el que contiene un hueso `Hips`. |
| `--textures <carpeta>` | Dónde buscar texturas (por defecto `../textures`, `./textures` o junto al FBX). |
| `--tex <material>=<fichero>` | Fuerza la textura de un material (repetible). |
| `--exclude <malla>` | Deja fuera una malla (repetible). Por defecto se excluyen `Outline`, `Spear` e `iPad`. |
| `--include-props` | No excluye `Spear` ni `iPad`. |
| `--blend` / `--mask <material>` | Fuerza mezcla alfa o recorte por alfa. |
| `--height <m>` | Altura final del cuerpo; si no se da se deduce de la unidad del FBX (o 1,55 m si no cuadra). |
| `--title` / `--author` | Metadatos del VRM. |
| `--info` | Solo informa de lo que encontraría, sin escribir. |

## Qué hace

1. **Lee el FBX binario** (versiones 7.x, tablas comprimidas con zlib) y arma el grafo de objetos y conexiones (`FbxReader`, `FbxScene`).
2. **Esqueleto:** toma los `LimbNode` de la armadura. La pose de reposo sale del `TransformLink` de los clusters; los huesos sin
   cluster se calculan con las transformaciones locales de FBX (traslación, rotación con pre/post-rotación y orden de Euler, escala,
   pivotes). Se quita la escala que trae el objeto armadura (p. ej. ×100) y se conserva giro y posición.
3. **Mallas:** triangula los polígonos, separa vértices por normal y UV, parte por material, descarta las caras del material
   `Outline` (casco invertido de contorno), lleva los vértices al mundo con la matriz del objeto, y deja los **4 mayores pesos**
   de piel por vértice.
4. **Formas morfológicas** (`BlendShape`): una por canal, como desplazamientos de posición. Las que no mueven nada en una malla se omiten.
5. **Humanoide:** mapea nombres habituales (`Hips`, `Right leg/knee/ankle`, `Left arm/elbow/wrist`, `Thumb0_L`, `IndexFinger2_R`,
   `Eye_L`…) a los huesos de VRM 1.0 (`Humanoid.Map`). Los huesos auxiliares (IK, falda, alas, pelo) se conservan solo si tienen pesos.
6. **Expresiones:** los presets VRM (`aa ih ou ee oh blink happy sad angry surprised relaxed`) se rellenan buscando formas por su
   nombre (`v_aa`, `e_(Blink)`, `m_ :)`…; tabla en `VrmWriter.PresetShapes`) y **todas las formas** quedan además como
   expresiones personalizadas (`custom`), que Raven lee por su nombre.
7. **Materiales:** color difuso y textura. Si el FBX no enlaza la textura, se busca por nombre (`UV0_*` → `*UV0_Albedo*`,
   o un fichero que empiece por el nombre del material). Los PNG con alfa se marcan como mezcla.
8. Escribe un GLB con la extensión `VRMC_vrm`.

## Límites conocidos

- Solo FBX **binario** (no el de texto) y ejes Y-arriba (Blender y Maya lo exportan así).
- Sin MToon ni *spring bones*: el material es PBR liso; el pelo y la falda no se mueven solos (Raven aún no los soporta).
- Las animaciones del FBX no se exportan (los clips llegarán con M2).
- Las texturas se incrustan tal cual (PNG o JPEG); no se reescalan. Un modelo con texturas grandes pesa decenas de MB.
- Los metadatos de licencia del VRM salen restrictivos (`onlyAuthor`, sin redistribución): ajústelos si el modelo es suyo.
- Raven decodifica JPEG **base** (secuencial); el progresivo no, y ese material queda de color liso.

## Probar el resultado

`tools/AvatarShot` dibuja un modelo a PNG con el mismo cargador y dibujo que Raven:

```
dotnet run --project tools/AvatarShot -c Release -- Models/Avatar.vrm salida.png --size 1200 --expr blink=1 --crop 400,100,400,400
dotnet run --project tools/AvatarShot -c Release -- Models/Avatar.vrm --list     # huesos humanoides y expresiones
```

Las pruebas (`tests/Raven.Tests/FbxConversionTests.cs`) construyen un FBX binario mínimo en memoria y comprueban el recorrido completo
FBX → VRM → `GltfLoader`.
