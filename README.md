# MangaReader

Aplicación de escritorio nativa para **Windows 11** destinada a importar, organizar, leer y realizar un seguimiento automático de mangas, cómics y novelas gráficas en formatos **CBR**, **CBZ** y **PDF**, funcionando 100 % de manera local y sin conexión.

## Stack técnico

- **Lenguaje y framework:** C# / .NET 10.0
- **Interfaz:** WinUI 3 (`Microsoft.WindowsAppSDK` 2.7.2, modo *Unpackaged*)
- **Arquitectura:** MVVM (`CommunityToolkit.Mvvm` 8.4.2) en capas independientes
- **Persistencia:** SQLite (`Microsoft.Data.Sqlite` 10.0.16, modo WAL + *debounce*)
- **CBR / CBZ:** `SharpCompress` 0.50.12
- **PDF:** `PDFtoImage` 6.0.0 (PDFium + SkiaSharp)
- **Pruebas:** xUnit

## Estructura de la solución

- `src/MangaReader.Core`: dominio puro, `VolumeOrderParser`, `SpreadCalculator`, `ReadingSessionTracker`, contratos `ISyncableEntity` y abstracciones de repositorios.
- `src/MangaReader.Data`: conexión SQLite en modo WAL, esquema inicial y repositorios (`LibraryRepository`, `ProgressRepository`, `PreferencesRepository`).
- `src/MangaReader.Documents`: `ArchiveImageReader` (CBZ/CBR), `PdfDocumentReader` (PDFium), `DocumentReaderFactory` (*magic bytes*), `ImageResizer` (WebP), `PageMemoryCache` (LRU), `FileHasher` (SHA-256) y `LibraryImportService`.
- `src/MangaReader.App`: aplicación WinUI 3 (`Inicio`, `Biblioteca`, `Importar`, `Configuración`, `ReaderPage`), `ThemeService` con transición *Fade*, registro de errores locales y DI.
- `tests/MangaReader.Tests`: pruebas unitarias e integración con xUnit.
- `scripts/publish-portable.ps1`: publicación Release portable `win-x64` / `win-arm64`.
- `installer/MangaReader.iss`: script de Inno Setup para generar un instalador tradicional sin certificado MSIX.

## Rutas locales

Los datos internos se guardan en `%LOCALAPPDATA%\MangaReader\`:
- `mangareader.db` (base de datos SQLite en modo WAL)
- `Covers\` (portadas WebP extraídas)
- `Thumbnails\` (miniaturas WebP)
- `Library\` (ubicación administrada predeterminada para copias manuales, configurable desde **Configuración**)
- `logs\error.log` (registro de errores inesperados)

Los archivos originales importados nunca se modifican ni se mueven automáticamente.

## Requisitos de desarrollo

1. Windows 11 con **SDK de .NET 10.0** (`winget install Microsoft.DotNet.SDK.10`).
2. **Visual Studio Code** (con C# Dev Kit) o **Visual Studio 2022/2026** (workload de escritorio .NET / Windows App SDK).

## Comandos principales

```powershell
# Restaurar dependencias
dotnet restore MangaReader.sln

# Ejecutar todas las pruebas automatizadas
dotnet test tests/MangaReader.Tests/MangaReader.Tests.csproj

# Compilar la aplicación WinUI 3 (Debug x64)
dotnet build src/MangaReader.App/MangaReader.App.csproj -c Debug -p:Platform=x64

# Ejecutar la aplicación en modo desarrollo
dotnet run --project src/MangaReader.App/MangaReader.App.csproj -p:Platform=x64
```

## Publicación y distribución (Fase 5)

### Versión portable (`.exe` + runtime incluido, sin instalador)

```powershell
.\scripts\publish-portable.ps1 -CreateZip
```

Genera:
- Carpeta portable: `dist\MangaReader-portable-win-x64\`
- Paquete listo para compartir: `dist\MangaReader-portable-win-x64.zip`

### Instalador tradicional (Inno Setup)

1. Ejecutá primero `.\scripts\publish-portable.ps1`.
2. Abrí `installer\MangaReader.iss` con **Inno Setup 6** y compilalo (o ejecutá `ISCC.exe installer\MangaReader.iss`).
3. El instalador resultante se genera en `dist\installer\MangaReader-Setup-1.0.0-win-x64.exe` y no requiere permisos de administrador ni certificados MSIX.

## Reglas de lectura confirmadas

- **Primera página individual:** en **RTL (manga)** se muestra sola a la **derecha**; en **LTR (cómic)** se muestra sola a la **izquierda**.
- **Lecturas activas:** abrir un tomo no inicia lectura; se incorpora a los últimos **5 tomos activos** recién al visualizar la segunda página.
- **Progreso independiente:** cada tomo conserva su porcentaje real aunque salga del Top 5.
