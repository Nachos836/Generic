# Source generators

[<kbd>◀ Back</kbd>](../README.md)

**Documentation**
- [Language of blocks](Documentation/language-of-blocks.md) — the API through which a generator describes the C# code it writes.

The Roslyn source generators that ship inside this repository's packages, with the shared projects they build from and their tests. The generators' solution opens all of them together.

- `Generator.InspectorAttributesEditor` — writes inspector drawers for `[Button]` methods of the InspectorAttributes package.
- `Generator.InspectorAttributesEditor.Tests` — runs the generator against source code the way the editor's compiler does.
- `Generator.Inventory` — writes the inventory union, inventory, pickable and visitor APIs for `[GeneratedInventoryItem]` interfaces. Its [README](Generator.Inventory/README.md) records the usage, the contract and the known gaps.
- `Generator.Inventory.Tests` — runs the inventory generator against source code and compares the output with golden texts.
- Shared projects — code that a generator imports as source:
  - `Shared.CodeGeneration.Scoped` — the language of blocks and the renderer that lays the code out.
  - `Shared.Generator` — the common generator parts: sessions, hint names, diagnostics.
  - `Shared.DotNetCompatibility` — the compiler polyfills and the `System` usings.
  - `Shared.UnityBridge` — stubs, usings and preprocessor symbols of Unity.
  - `Shared.ThirdParty` — stubs and usings of our own packages. Its stubs use Unity ones, so import `Shared.UnityBridge` with it.

## How a generator is built

1. Analysis turns the user's code into a pipeline model with value equality.
2. An emitter describes each output file as one `CompilationUnit` that reads like the C# it produces.
3. A session compiles the files together with the user's code and keeps the previous version if they fail.
4. Golden tests fix the exact output. The generated code is written by hand first, then the generator is made to match it.
5. The generator is published as a DLL into its package, where Unity runs it.
