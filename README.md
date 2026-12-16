# BlazorFlow

Librería nativa de editores de grafos visuales y flujos basados en nodos para **Blazor (.NET 8+)**, construida con arquitectura híbrida **Mirrored State + Intent Dispatch** (motor gráfico en TypeScript / HTML5 Canvas 2D + nodos Razor en DOM acelerado por GPU).

## Estructura del Repositorio

```text
BlazorFlow.sln
├── docs/
│   └── retos-tecnicos-y-arquitectura.md
├── src/
│   ├── BlazorFlow.Core/        # Dominio puro (.NET 8+), sin dependencias UI
│   ├── BlazorFlow.Blazor/      # Razor Class Library + motor TypeScript (esbuild)
│   └── BlazorFlow.Demo/        # Aplicación interactiva Blazor WebAssembly
└── tests/
    └── BlazorFlow.Tests/       # Tests unitarios (xUnit)
```

## Requisitos de Desarrollo

- **.NET SDK 8.0+**
- **Node.js 20+** (para compilar el motor TypeScript vía `esbuild` integrado en MSBuild)

## Compilación y Ejecución

```powershell
dotnet build
dotnet test
dotnet run --project src/BlazorFlow.Demo
```
