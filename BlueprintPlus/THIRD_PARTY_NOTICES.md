# Third-party notices

## BlueprintTweaks

The heavy-feature implementations under `src/Port/`
(blueprint mirroring, blueprints on gas giants, locked-recipe pasting,
drag remove and factory undo) are independent rewrites that follow the
behaviour and patch points studied in **BlueprintTweaks**
by kremnev8 and contributors:
<https://github.com/limoka/DSP-Mods/tree/master/Mods/BlueprintTweaks>

Those portions are used under the MIT License:

```
MIT License

Copyright (c) 2021 kremnev8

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

The first integration was a direct port; it was then rewritten for BlueprintPlus:
the Nebula and CommonAPI dependencies were removed, configuration and logging
were remapped to the BlueprintPlus mod, entry points were guarded for single-player
use, and the implementation structure was reworked. BlueprintTweaks' MIT
licence and the attribution above are kept for the design and patch points
this work is based on.
