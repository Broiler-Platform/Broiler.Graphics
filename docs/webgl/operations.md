# WebGL layer: operations and their errors

Every operation of WebGL 1 and of the extensions that Broiler has, the sections of the
[WebGL 1.0 specification](https://registry.khronos.org/webgl/specs/latest/1.0/) that say something about
it, and the errors that it can give. Where WebGL adds nothing, the errors are those of the OpenGL ES 2.0
specification.

The tests read this table (roadmap [M3-15](roadmap.md#m3-the-webgl-1-core)). They run all cases in
`src/tests/Broiler.Graphics.WebGL.JSeal.Tests/Scripts/cases`, whose answers come from Chromium, and fail if

- an operation of the interface is not in the table, or the other way round;
- no case shows an operation without an error;
- no case shows one of its errors;
- a case shows an error that is not in the table.

What the table leaves out, because it is the same everywhere:

- An object of another context, or one from before the context was lost, gives `OPERATION`. That is why
  operations that take an object can give it. Those that begin with `is` answer `false` instead.
- An object that was deleted gives `OPERATION` as well. Most operations give `VALUE` for a program or a
  shader, because for OpenGL its number means nothing any more.
- As long as the context is lost, operations do nothing and give no error. `getError` answers
  `CONTEXT_LOST_WEBGL` once.
- Arguments of the wrong type are no errors of WebGL. The page gets a `TypeError`.

| In the table | Error |
| --- | --- |
| `VALUE` | `INVALID_VALUE` |
| `ENUM` | `INVALID_ENUM` |
| `OPERATION` | `INVALID_OPERATION` |
| `FRAMEBUFFER` | `INVALID_FRAMEBUFFER_OPERATION` |
| `MEMORY` | `OUT_OF_MEMORY` |

## The context

| Operation | Section | Errors |
| --- | --- | --- |
| `getContextAttributes` | 5.14.2 | none |
| `isContextLost` | 5.14.13 | none |
| `drawingBufferStorage` | 2.2 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `getSupportedExtensions` | 5.14.14 | none |
| `getExtension` | 5.14.14 | none |

## State

| Operation | Section | Errors |
| --- | --- | --- |
| `activeTexture` | 5.14.3 | `ENUM` |
| `blendColor` | 5.14.3 | none |
| `blendEquation` | 5.14.3 | `ENUM` |
| `blendEquationSeparate` | 5.14.3 | `ENUM` |
| `blendFunc` | 5.14.3, 6.15 | `ENUM`, `OPERATION` |
| `blendFuncSeparate` | 5.14.3, 6.15 | `ENUM`, `OPERATION` |
| `clearColor` | 5.14.3 | none |
| `clearDepth` | 5.14.3 | none |
| `clearStencil` | 5.14.3 | none |
| `colorMask` | 5.14.3 | none |
| `cullFace` | 5.14.3 | `ENUM` |
| `depthFunc` | 5.14.3 | `ENUM` |
| `depthMask` | 5.14.3 | none |
| `depthRange` | 5.14.3, 6.14 | `OPERATION` |
| `disable` | 5.14.3 | `ENUM` |
| `enable` | 5.14.3 | `ENUM` |
| `frontFace` | 5.14.3 | `ENUM` |
| `getParameter` | 5.14.3 | `ENUM`, `OPERATION` |
| `getError` | 5.14.3 | none |
| `hint` | 5.14.3 | `ENUM` |
| `isEnabled` | 5.14.3 | `ENUM` |
| `lineWidth` | 5.14.3, 6.30 | `VALUE` |
| `pixelStorei` | 5.14.3, 6.10 | `VALUE`, `ENUM` |
| `polygonOffset` | 5.14.3 | none |
| `sampleCoverage` | 5.14.3 | none |
| `stencilFunc` | 5.14.3 | `ENUM` |
| `stencilFuncSeparate` | 5.14.3, 6.12 | `ENUM` |
| `stencilMask` | 5.14.3 | none |
| `stencilMaskSeparate` | 5.14.3, 6.12 | `ENUM` |
| `stencilOp` | 5.14.3 | `ENUM` |
| `stencilOpSeparate` | 5.14.3 | `ENUM` |

## Viewing and clipping

| Operation | Section | Errors |
| --- | --- | --- |
| `scissor` | 5.14.4 | `VALUE` |
| `viewport` | 5.14.4 | `VALUE` |

## Buffers

| Operation | Section | Errors |
| --- | --- | --- |
| `bindBuffer` | 5.14.5, 6.1 | `ENUM`, `OPERATION` |
| `bufferData` | 5.14.5 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `bufferSubData` | 5.14.5 | `VALUE`, `ENUM`, `OPERATION` |
| `createBuffer` | 5.14.5 | none |
| `deleteBuffer` | 5.14.5 | `OPERATION` |
| `getBufferParameter` | 5.14.5 | `ENUM`, `OPERATION` |
| `isBuffer` | 5.14.5 | none |

## Framebuffers

| Operation | Section | Errors |
| --- | --- | --- |
| `bindFramebuffer` | 5.14.6 | `ENUM`, `OPERATION` |
| `checkFramebufferStatus` | 5.14.6, 6.8 | `ENUM` |
| `createFramebuffer` | 5.14.6 | none |
| `deleteFramebuffer` | 5.14.6 | `OPERATION` |
| `framebufferRenderbuffer` | 5.14.6, 6.8 | `ENUM`, `OPERATION` |
| `framebufferTexture2D` | 5.14.6, 6.8 | `VALUE`, `ENUM`, `OPERATION` |
| `getFramebufferAttachmentParameter` | 5.14.6 | `ENUM`, `OPERATION` |
| `isFramebuffer` | 5.14.6 | none |

## Renderbuffers

| Operation | Section | Errors |
| --- | --- | --- |
| `bindRenderbuffer` | 5.14.7 | `ENUM`, `OPERATION` |
| `createRenderbuffer` | 5.14.7 | none |
| `deleteRenderbuffer` | 5.14.7 | `OPERATION` |
| `getRenderbufferParameter` | 5.14.7 | `ENUM`, `OPERATION` |
| `isRenderbuffer` | 5.14.7 | none |
| `renderbufferStorage` | 5.14.7 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |

## Textures

| Operation | Section | Errors |
| --- | --- | --- |
| `bindTexture` | 5.14.8, 6.3 | `ENUM`, `OPERATION` |
| `compressedTexImage2D` | 5.14.8, 6.19 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `compressedTexSubImage2D` | 5.14.8, 6.19 | `VALUE`, `ENUM`, `OPERATION` |
| `copyTexImage2D` | 5.14.8, 6.9, 6.11, 6.28 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER`, `MEMORY` |
| `copyTexSubImage2D` | 5.14.8, 6.11, 6.28 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `createTexture` | 5.14.8 | none |
| `deleteTexture` | 5.14.8 | `OPERATION` |
| `generateMipmap` | 5.14.8 | `ENUM`, `OPERATION`, `MEMORY` |
| `getTexParameter` | 5.14.8 | `ENUM`, `OPERATION` |
| `isTexture` | 5.14.8 | none |
| `texImage2D` | 5.14.8, 6.9, 6.10 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `texParameterf` | 5.14.8 | `VALUE`, `ENUM`, `OPERATION` |
| `texParameteri` | 5.14.8 | `VALUE`, `ENUM`, `OPERATION` |
| `texSubImage2D` | 5.14.8, 6.10, 6.25 | `VALUE`, `ENUM`, `OPERATION` |

## Programs and shaders

| Operation | Section | Errors |
| --- | --- | --- |
| `attachShader` | 5.14.9 | `VALUE`, `OPERATION` |
| `bindAttribLocation` | 5.14.9, 6.21, 6.23, 6.31 | `VALUE`, `OPERATION` |
| `compileShader` | 5.14.9 | `VALUE`, `OPERATION` |
| `createProgram` | 5.14.9 | none |
| `createShader` | 5.14.9 | `ENUM` |
| `deleteProgram` | 5.14.9 | `OPERATION` |
| `deleteShader` | 5.14.9 | `OPERATION` |
| `detachShader` | 5.14.9 | `VALUE`, `OPERATION` |
| `getAttachedShaders` | 5.14.9 | `VALUE`, `OPERATION` |
| `getProgramInfoLog` | 5.14.9 | `VALUE`, `OPERATION` |
| `getProgramParameter` | 5.14.9 | `VALUE`, `ENUM`, `OPERATION` |
| `getShaderInfoLog` | 5.14.9 | `VALUE`, `OPERATION` |
| `getShaderParameter` | 5.14.9 | `VALUE`, `ENUM`, `OPERATION` |
| `getShaderPrecisionFormat` | 5.14.9 | `ENUM` |
| `getShaderSource` | 5.14.9 | `VALUE`, `OPERATION` |
| `isProgram` | 5.14.9 | none |
| `isShader` | 5.14.9 | none |
| `linkProgram` | 5.14.9, 6.31, 6.43 | `VALUE`, `OPERATION` |
| `shaderSource` | 5.14.9, 6.21 | `VALUE`, `OPERATION` |
| `useProgram` | 5.14.9 | `OPERATION` |
| `validateProgram` | 5.14.9 | `VALUE`, `OPERATION` |

## Uniforms and attributes

| Operation | Section | Errors |
| --- | --- | --- |
| `disableVertexAttribArray` | 5.14.10 | `VALUE` |
| `enableVertexAttribArray` | 5.14.10 | `VALUE` |
| `getActiveAttrib` | 5.14.10 | `VALUE`, `OPERATION` |
| `getActiveUniform` | 5.14.10 | `VALUE`, `OPERATION` |
| `getAttribLocation` | 5.14.10, 6.21, 6.23 | `VALUE`, `OPERATION` |
| `getUniform` | 5.14.10 | `VALUE`, `OPERATION` |
| `getUniformLocation` | 5.14.10, 6.21, 6.23 | `VALUE`, `OPERATION` |
| `getVertexAttrib` | 5.14.10 | `VALUE`, `ENUM` |
| `getVertexAttribOffset` | 5.14.10 | `VALUE`, `ENUM` |
| `uniform1f` | 5.14.10 | `OPERATION` |
| `uniform2f` | 5.14.10 | `OPERATION` |
| `uniform3f` | 5.14.10 | `OPERATION` |
| `uniform4f` | 5.14.10 | `OPERATION` |
| `uniform1i` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform2i` | 5.14.10 | `OPERATION` |
| `uniform3i` | 5.14.10 | `OPERATION` |
| `uniform4i` | 5.14.10 | `OPERATION` |
| `uniform1fv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform2fv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform3fv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform4fv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform1iv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform2iv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform3iv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniform4iv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniformMatrix2fv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniformMatrix3fv` | 5.14.10 | `VALUE`, `OPERATION` |
| `uniformMatrix4fv` | 5.14.10 | `VALUE`, `OPERATION` |
| `vertexAttrib1f` | 5.14.10 | `VALUE` |
| `vertexAttrib2f` | 5.14.10 | `VALUE` |
| `vertexAttrib3f` | 5.14.10 | `VALUE` |
| `vertexAttrib4f` | 5.14.10 | `VALUE` |
| `vertexAttrib1fv` | 5.14.10 | `VALUE` |
| `vertexAttrib2fv` | 5.14.10 | `VALUE` |
| `vertexAttrib3fv` | 5.14.10 | `VALUE` |
| `vertexAttrib4fv` | 5.14.10 | `VALUE` |
| `vertexAttribPointer` | 5.14.10, 6.2, 6.5, 6.13, 6.16 | `VALUE`, `ENUM`, `OPERATION` |

## Drawing and reading

| Operation | Section | Errors |
| --- | --- | --- |
| `clear` | 5.14.11, 6.29 | `VALUE`, `FRAMEBUFFER` |
| `drawArrays` | 5.14.11, 6.6, 6.27, 6.29, 6.37, 6.38 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `drawElements` | 5.14.11, 6.5, 6.6, 6.7, 6.27, 6.29, 6.37, 6.38 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `finish` | 5.14.11 | none |
| `flush` | 5.14.11 | none |
| `readPixels` | 5.14.12, 6.11, 6.28 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |

## Extensions

| Operation | Extension | Errors |
| --- | --- | --- |
| `drawArraysInstancedANGLE` | `ANGLE_instanced_arrays` | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `drawElementsInstancedANGLE` | `ANGLE_instanced_arrays` | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `vertexAttribDivisorANGLE` | `ANGLE_instanced_arrays` | `VALUE` |
| `bindVertexArrayOES` | `OES_vertex_array_object` | `OPERATION` |
| `createVertexArrayOES` | `OES_vertex_array_object` | none |
| `deleteVertexArrayOES` | `OES_vertex_array_object` | `OPERATION` |
| `isVertexArrayOES` | `OES_vertex_array_object` | none |
| `getTranslatedShaderSource` | `WEBGL_debug_shaders` | `OPERATION` |
| `drawBuffersWEBGL` | `WEBGL_draw_buffers` | `VALUE`, `OPERATION` |
| `loseContext` | `WEBGL_lose_context` | `OPERATION` |
| `restoreContext` | `WEBGL_lose_context` | `OPERATION` |
