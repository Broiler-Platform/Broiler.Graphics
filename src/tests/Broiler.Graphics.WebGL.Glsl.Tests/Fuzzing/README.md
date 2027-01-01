# Random shaders

Every night, a workflow makes new shaders and looks for one that the front end or a driver cannot take
([roadmap](../../../../docs/webgl/roadmap.md#m4-the-glsl-es-front-end), M4-11). The ordinary tests try the
first 1,600 of them, half of them for WebGL 2.

| File | Contents |
| --- | --- |
| `FuzzCase.cs` | The kinds of random shaders. A number always stands for the same one |
| `ShaderChanges.cs` | Changes recorded shaders, and shortens those that show something |
| `RandomShader.cs`, `RandomShader.Es300.cs` | Writes shaders that are valid and have one right result, and wild ones full of infinite numbers. The second file has what only GLSL ES 3.00 has |
| `RandomProgram.cs`, `RandomProgramOfEs300.cs` | Writes pairs of shaders that may or may not fit together |
| `LargeShaders.cs`, `LargeShaders.Es300.cs` | Recipes for shaders that grow, each in another way |
| `HeavyShaders.cs` | The heaviest shaders that still make sense. No limit may be in their way |
| `FuzzRun.cs` | The long run with the front end and a driver |
| `compare.mjs` | The comparison of random shaders with Chromium, and its judgement about the drawings of Mesa |
| `compare-pieces.mjs` | The same for every change of one word in the recorded pieces of shaders |
| `both-sides.mjs`, `FuzzAnswers.cs` | What these two use to ask Chromium and the front end |

| Kind | What it is | What has to hold |
| --- | --- | --- |
| Words | A recorded shader with one to three other words | The driver takes what the front end accepts. Chromium has the same opinion |
| Characters, Pieces | Text with little sense | There is an answer |
| Linking | Two random shaders | The driver links what the front end links, with no other variables. Chromium agrees about both |
| Drawing | A valid program | Our text draws the same as the page's, on Mesa and in Chromium |
| Unset | A program that reads variables before it sets them. Here, every loop hides its end from the driver, not only long ones | They are zero, so it draws the same as with the zeros written out |
| Wild | A short program that divides by zero, reads textures at infinity and ends loops with numbers far away | The process survives |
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

With `--webgl 2`, the shaders are for WebGL 2, and nearly all of them are written in GLSL ES 3.00. This goes for
`compare.mjs` below as well. The same number then stands for another shader.

The comparison with Chromium needs a Node.js that finds Playwright, in the version that
[nightly.yml](../../../../.github/workflows/nightly.yml) names. Run it in this folder:

```sh
node compare.mjs --from 1 --count 2000 --out findings
```

After a change of the parser or the checker, this finds what random words may miss for a long time. It makes more
than ten million small shaders from the [corpus](../Corpus/README.md), so it is not for every night:

```sh
for webgl in 1 2; do for part in 0 1 2 3; do node compare-pieces.mjs --webgl $webgl --part $part/4 & done; wait; done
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

Then there are five possibilities:

- **The front end is wrong.** Correct it, and keep the shortened shader as a test, or in the
  [corpus](../Corpus/README.md) if it is a question for Chromium.
- **The driver is wrong**, and the front end can write something else for it. That is how the clamp for
  coordinates and the guard for divisions came about. The driver goes on the list of M11-3.
- **Chromium differs, and the specification says something else.** `both-sides.mjs` has a list of these, and the
  corpus has the reasons.
- **The generator is wrong**, because its shader has no single right result. The language leaves open what
  comes out if one expression changes a variable and uses it as well, for example.
- **A compiler behind the driver is wrong**, but only with our text. That is still a finding, because something
  in our text brings it to its mistake, and the front end can write something else. Mesa's software driver
  translates shaders with LLVM. If the result is right with `GALLIVM_PERF=nopt` in the environment, LLVM is the
  one. That is how the hidden ends of loops became the same for all pixels. And since Chromium read wrong numbers
  from some arrays, they get their zeros from a loop from four elements on.

Chromium's software driver is wrong about some vectors, too, if they are all zero and the shader shows it. There,
the page's own text is enough. After `bvec4 q; bvec2 b = not(q.yx);`, `b` is false in both parts, and
`min(a, 99) == ivec3(0)` is false for an `a` of three zeros. So if Chromium draws our text wrongly, but Mesa draws
from it what Chromium draws from the page's, that is explained. The run only fails if it happens more often than
chance allows. It is also explained if both draw the same from our text, and do not agree about the page's.

Mesa also draws the page's own text wrongly now and then. What is known about that is [below](#mistakes-of-drivers),
and random drawings leave it out, or Mesa gets only our text. So if Mesa still draws something else from ours, the
run with a driver does not know who is right. It calls the file `unsure-…`, and Chromium has to say it:

```sh
node compare.mjs --judge findings --out findings/judged
```

LLVM can also crash, mostly for loops in large shaders. Then the run goes on in a new process, and says whether
our text has done it, the page's, or both. The file is called `driver-…` and is no finding. In the kind Unset it is
mostly ours, because there every loop stays one, and Mesa repeats the short ones of the page's text instead. If it
was only ours in the other kinds night after night, that would be worth a look.

A crash cannot be shortened on the spot, but this does it, with a process for each attempt:

```sh
dotnet run --project src/tests/Broiler.Graphics.WebGL.Glsl.Tests -c Release --no-build -- fuzz --shorten findings/Wild-7.txt
```

## Mistakes of drivers

The list of drivers (M11-3) will need these. All of them are from Mesa 25.2.8 with its software driver. `switch`,
`do`, the matrices and the exchanged arrays go wrong in the part that all of Mesa's drivers share. Where the front end
writes something else, `DriverTests` has a drawing for it.

| In the shader | What Mesa does | What the front end writes |
| --- | --- | --- |
| `texture2D(image, vec2(0.0 / 0.0))` | Ends the process | Clamped coordinates |
| The smallest whole number divided by -1, also where Mesa divides by itself to see when a loop ends | Ends the process | A division that cannot overflow, and a loop that hides its end |
| `list[i].a = a;` with whole arrays and a `mediump` index | Ends the process while it translates | The index goes through a function with `highp` |
| `continue` inside two `switch` statements, one in the other | Starts the outer `switch` again, and can go on like that forever | A flag and `break`, and then `continue` outside of the inner one |
| `do { int i = 9; if (on) continue; } while (i < 3);` | Checks the inner `i` at `continue` | Another name for the inner variable |
| `t = a; a = b; b = t;` with matrices or arrays that the shader also reads with an index that is not constant | Loses one of them, or never finishes the shader. WebGL 1 is enough: `mat2 v[2]; mat2 t = v[0]; v[0] = v[1]; v[1] = t;` | Indices that Mesa cannot know, wherever an element of such an array goes on as it is |
| `mat4(mat4x3(2.0))`, `mat4x2(mat2(2.0))` or `mat4x2(2.0)`, if it is constant | Forgets a 1 on the diagonal, or puts a number into the last column | All numbers of the matrix |
| More than about 80 times `if (…) return …;` in a row, or `if (…) continue;` in one loop | Ignores the conditions after that. The colour is wrong, and a loop may not end | The same as the page. No remedy is known. A loop around it, in which `return` becomes `break`, does not help |

Chromium's own software driver makes one more, apart from the vectors of zeros above. After
`switch (0) { case 1: int i = ++j; }`, `j` has changed although nothing ever gets to that label.

A number means another shader as soon as somebody changes the generator. So a long shader that shows a mistake is
kept in `Faults`. Both are about LLVM 20.1.2, the compiler behind Mesa, and `GALLIVM_PERF=nopt` in the environment
helps against both.

| File | What happens |
| --- | --- |
| `llvm-crash.txt` | LLVM crashes, with the page's own text as well |
| `llvm-wrong-colour.frag` | A comparison with zero goes wrong after a loop that takes another number of rounds for each pixel. In WebGL 1, pages cannot write such a loop |

```sh
dotnet run --project src/tests/Broiler.Graphics.WebGL.Glsl.Tests -c Release --no-build -- fuzz --file src/tests/Broiler.Graphics.WebGL.Glsl.Tests/Fuzzing/Faults/llvm-crash.txt
```
