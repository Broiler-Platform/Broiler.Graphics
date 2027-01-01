# Random shaders

Every night, a workflow makes new shaders and looks for one that the front end or a driver cannot take
([roadmap](../../../../docs/webgl/roadmap.md#m4-the-glsl-es-front-end), M4-11). The ordinary tests try the
first few hundred of them.

| File | Contents |
| --- | --- |
| `FuzzCase.cs` | The kinds of random shaders. A number always stands for the same one |
| `ShaderChanges.cs` | Changes recorded shaders, and shortens those that show something |
| `RandomShader.cs` | Writes shaders that are valid and have one right result, and wild ones full of infinite numbers |
| `RandomProgram.cs` | Writes pairs of shaders that may or may not fit together |
| `LargeShaders.cs` | Recipes for shaders that grow, each in another way |
| `HeavyShaders.cs` | The heaviest shaders that still make sense. No limit may be in their way |
| `FuzzRun.cs` | The long run with the front end and a driver |
| `compare.mjs` | The comparison of random shaders with Chromium |
| `compare-pieces.mjs` | The same for every change of one word in the recorded pieces of shaders |
| `both-sides.mjs`, `FuzzAnswers.cs` | What these two use to ask Chromium and the front end |

| Kind | What it is | What has to hold |
| --- | --- | --- |
| Words | A recorded shader with one to three other words | The driver takes what the front end accepts. Chromium has the same opinion |
| Characters, Pieces | Text with little sense | There is an answer |
| Linking | Two random shaders | The driver links what the front end links, with no other variables. Chromium agrees about both |
| Drawing | A valid program | The page's text and ours draw the same, on Mesa and in Chromium |
| Unset | A program that reads variables before it sets them | They are zero, so it draws the same as with the zeros written out |
| Wild | A short program that divides by zero and reads textures at infinity | The process survives |
| Grown, Large | A shader that is as much as the front end allows, or a little more | The front end needs less than 5 seconds and 1 GB, the driver less than 30 seconds at an eighth of the limit |

## Running it

Build the tests first:

```sh
dotnet build src/tests/Broiler.Graphics.WebGL.Glsl.Tests -c Release
```

This needs Linux with Mesa. Without a driver there is `--context none`, which only tests the front end:

```sh
dotnet run --project src/tests/Broiler.Graphics.WebGL.Glsl.Tests -c Release --no-build -- fuzz --from 1 --minutes 10 --context es --out findings
```

This needs a Node.js that finds Playwright, in the version that
[nightly.yml](../../../../.github/workflows/nightly.yml) names. Run it in this folder:

```sh
node compare.mjs --from 1 --count 2000 --out findings
```

After a change of the parser or the checker, this finds what random words may miss for a long time. It makes more
than three million small shaders from the [corpus](../Corpus/README.md), so it is not for every night:

```sh
for part in 0 1 2 3; do node compare-pieces.mjs --part $part/4 & done; wait
```

## What to do with a finding

Each finding is a file with the name of its kind and its number. It has the reason, the shortened shader and
the whole one. To look at it again after a change, run its number:

```sh
dotnet run --project src/tests/Broiler.Graphics.WebGL.Glsl.Tests -c Release --no-build -- fuzz --kind Drawing --from 6000950 --count 1
```

```sh
node compare.mjs --kinds Drawing --from 6000950 --count 1
```

Then there are four possibilities:

- **The front end is wrong.** Correct it, and keep the shortened shader as a test, or in the
  [corpus](../Corpus/README.md) if it is a question for Chromium.
- **The driver is wrong**, and the front end can write something else for it. That is how the clamp for
  coordinates and the guard for divisions came about. The driver goes on the list of M11-3.
- **Chromium differs, and the specification says something else.** `both-sides.mjs` has a list of these, and the
  corpus has the reasons.
- **The generator is wrong**, because its shader has no single right result. The language leaves open what
  comes out if one expression changes a variable and uses it as well, for example.

Mesa's software driver translates shaders with LLVM, and version 20 of that makes mistakes with a few of the
large ones. It can crash. Then the run goes on in a new process, and says in which library it happened. Or it
draws something else, but not if `GALLIVM_PERF=nopt` tells it not to optimize. The run tries that for each other
colour. In both cases the file is called `driver-…` and is no finding.

A crash cannot be shortened on the spot, but this does it, with a process for each attempt:

```sh
dotnet run --project src/tests/Broiler.Graphics.WebGL.Glsl.Tests -c Release --no-build -- fuzz --shorten findings/Wild-7.txt
```

## Mistakes of drivers

A number means another shader as soon as somebody changes the generator. So a shader that shows a mistake of a
driver is kept in `Faults`. The list of drivers (M11-3) will need them.

| File | Driver | What happens | What helps |
| --- | --- | --- | --- |
| `llvm-crash.txt` | Mesa 25.2.8 with LLVM 20.1.2 | LLVM crashes, also with the page's own text | `GALLIVM_PERF=nopt` |
| `llvm-wrong-colour.txt` | The same | Our text draws something else than the page's. In Chromium, both draw what Mesa draws from the page's | `GALLIVM_PERF=nopt` |

```sh
dotnet run --project src/tests/Broiler.Graphics.WebGL.Glsl.Tests -c Release --no-build -- fuzz --file src/tests/Broiler.Graphics.WebGL.Glsl.Tests/Fuzzing/Faults/llvm-crash.txt
```
