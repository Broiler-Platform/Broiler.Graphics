# WebGL layer: operations and their errors

Every operation of WebGL 1 and of the extensions that Broiler has, the sections of the
[WebGL 1.0 specification](https://registry.khronos.org/webgl/specs/latest/1.0/) that say something about
it, and the errors that it can give. Where WebGL adds nothing, the errors are those of the OpenGL ES 2.0
specification. What WebGL 2 adds is [at the end](#webgl-2).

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
| `getSupportedProfiles` | `WEBGL_compressed_texture_astc` | none |
| `getTranslatedShaderSource` | `WEBGL_debug_shaders` | `OPERATION` |
| `drawBuffersWEBGL` | `WEBGL_draw_buffers` | `VALUE`, `OPERATION` |
| `loseContext` | `WEBGL_lose_context` | `OPERATION` |
| `restoreContext` | `WEBGL_lose_context` | `OPERATION` |
| `multiDrawArraysWEBGL` | `WEBGL_multi_draw` | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `multiDrawArraysInstancedWEBGL` | `WEBGL_multi_draw` | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `multiDrawElementsWEBGL` | `WEBGL_multi_draw` | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `multiDrawElementsInstancedWEBGL` | `WEBGL_multi_draw` | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |

## WebGL 2

A context for WebGL 2 has all operations above, and most of them with the same errors. What follows is new. The
sections are those of the [WebGL 2.0 specification](https://registry.khronos.org/webgl/specs/latest/2.0/). Where it
adds nothing, the errors are those of the OpenGL ES 3.0 specification.

The tests go through this part as well, with the cases that run on contexts for WebGL 2. The file
`cases/webgl2/rules.js` has one case for each part of section 6, which lists what WebGL 2 does not take from OpenGL
ES 3.0. Another test fails if one of the 47 is missing.

### What has other errors than in WebGL 1

| Operation | Section | Errors |
| --- | --- | --- |
| `clear` | 4.7.11, 6.10 | `VALUE`, `OPERATION`, `FRAMEBUFFER` |

### State and buffers

| Operation | Section | Errors |
| --- | --- | --- |
| `bindBufferBase` | 4.7.16, 6.1 | `VALUE`, `ENUM`, `OPERATION` |
| `bindBufferRange` | 4.7.16, 6.1, 6.38 | `VALUE`, `ENUM`, `OPERATION` |
| `copyBufferSubData` | 4.7.3, 6.2, 6.3 | `VALUE`, `ENUM`, `OPERATION` |
| `getBufferSubData` | 4.7.3, 6.3, 6.14 | `VALUE`, `ENUM`, `OPERATION` |
| `getIndexedParameter` | 4.7.2 | `VALUE`, `ENUM` |

### Framebuffers and renderbuffers

| Operation | Section | Errors |
| --- | --- | --- |
| `blitFramebuffer` | 4.7.4, 6.40 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `framebufferTextureLayer` | 4.7.4 | `VALUE`, `ENUM`, `OPERATION` |
| `getInternalformatParameter` | 4.7.5 | `ENUM` |
| `invalidateFramebuffer` | 4.7.4, 6.29 | `ENUM`, `OPERATION` |
| `invalidateSubFramebuffer` | 4.7.4, 6.29 | `VALUE`, `ENUM`, `OPERATION` |
| `readBuffer` | 4.7.4 | `ENUM`, `OPERATION` |
| `renderbufferStorageMultisample` | 4.7.5 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |

### Textures and samplers

| Operation | Section | Errors |
| --- | --- | --- |
| `bindSampler` | 4.7.13 | `VALUE`, `OPERATION` |
| `compressedTexImage3D` | 4.7.6, 6.37, 6.47 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `compressedTexSubImage3D` | 4.7.6, 6.37 | `VALUE`, `ENUM`, `OPERATION` |
| `copyTexSubImage3D` | 4.7.6 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `createSampler` | 4.7.13 | none |
| `deleteSampler` | 4.7.13 | `OPERATION` |
| `getSamplerParameter` | 4.7.13 | `ENUM`, `OPERATION` |
| `isSampler` | 4.7.13 | none |
| `samplerParameterf` | 4.7.13 | `VALUE`, `ENUM`, `OPERATION` |
| `samplerParameteri` | 4.7.13 | `VALUE`, `ENUM`, `OPERATION` |
| `texImage3D` | 4.7.6, 6.30, 6.35, 6.36 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `texStorage2D` | 4.7.6, 6.47 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `texStorage3D` | 4.7.6, 6.47 | `VALUE`, `ENUM`, `OPERATION`, `MEMORY` |
| `texSubImage3D` | 4.7.6, 6.30, 6.35, 6.36 | `VALUE`, `ENUM`, `OPERATION` |

### Programs, uniforms and attributes

| Operation | Section | Errors |
| --- | --- | --- |
| `getActiveUniformBlockName` | 4.7.16, 6.20 | `VALUE`, `OPERATION` |
| `getActiveUniformBlockParameter` | 4.7.16, 6.9, 6.20 | `VALUE`, `ENUM`, `OPERATION` |
| `getActiveUniforms` | 4.7.16, 6.9, 6.20 | `VALUE`, `ENUM`, `OPERATION` |
| `getFragDataLocation` | 4.7.7, 6.20 | `VALUE`, `OPERATION` |
| `getUniformBlockIndex` | 4.7.16, 6.20 | `VALUE`, `OPERATION` |
| `getUniformIndices` | 4.7.16, 6.20 | `VALUE`, `OPERATION` |
| `uniform1ui` | 4.7.8 | `OPERATION` |
| `uniform2ui` | 4.7.8 | `OPERATION` |
| `uniform3ui` | 4.7.8 | `OPERATION` |
| `uniform4ui` | 4.7.8 | `OPERATION` |
| `uniform1uiv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniform2uiv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniform3uiv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniform4uiv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniformMatrix2x3fv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniformMatrix2x4fv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniformMatrix3x2fv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniformMatrix3x4fv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniformMatrix4x2fv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniformMatrix4x3fv` | 4.7.8 | `VALUE`, `OPERATION` |
| `uniformBlockBinding` | 4.7.16 | `VALUE`, `OPERATION` |
| `vertexAttribDivisor` | 4.7.9 | `VALUE` |
| `vertexAttribI4i` | 4.7.8, 6.31 | `VALUE` |
| `vertexAttribI4iv` | 4.7.8, 6.31 | `VALUE` |
| `vertexAttribI4ui` | 4.7.8, 6.31 | `VALUE` |
| `vertexAttribI4uiv` | 4.7.8, 6.31 | `VALUE` |
| `vertexAttribIPointer` | 4.7.8, 6.31 | `VALUE`, `ENUM`, `OPERATION` |

### Vertex arrays

| Operation | Section | Errors |
| --- | --- | --- |
| `bindVertexArray` | 4.7.17 | `OPERATION` |
| `createVertexArray` | 4.7.17 | none |
| `deleteVertexArray` | 4.7.17 | `OPERATION` |
| `isVertexArray` | 4.7.17 | none |

### Drawing

| Operation | Section | Errors |
| --- | --- | --- |
| `clearBufferfi` | 4.7.11, 6.10 | `VALUE`, `ENUM`, `FRAMEBUFFER` |
| `clearBufferfv` | 4.7.11, 6.10 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `clearBufferiv` | 4.7.11, 6.10 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `clearBufferuiv` | 4.7.11, 6.10 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `drawArraysInstanced` | 4.7.9, 5.4, 6.3, 6.4, 6.6, 6.7, 6.21, 6.22, 6.31 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `drawBuffers` | 4.7.11, 6.4 | `VALUE`, `ENUM`, `OPERATION` |
| `drawElementsInstanced` | 4.7.9, 5.4, 6.3, 6.4, 6.6, 6.7, 6.18, 6.21, 6.22, 6.31 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |
| `drawRangeElements` | 4.7.9, 6.3, 6.4, 6.6, 6.7, 6.18, 6.21, 6.22, 6.31 | `VALUE`, `ENUM`, `OPERATION`, `FRAMEBUFFER` |

### Queries and fences

| Operation | Section | Errors |
| --- | --- | --- |
| `beginQuery` | 4.7.12 | `ENUM`, `OPERATION` |
| `clientWaitSync` | 4.7.14, 6.16, 6.39 | `VALUE`, `OPERATION` |
| `createQuery` | 4.7.12 | none |
| `deleteQuery` | 4.7.12, 6.42 | `OPERATION` |
| `deleteSync` | 4.7.14 | `OPERATION` |
| `endQuery` | 4.7.12 | `ENUM`, `OPERATION` |
| `fenceSync` | 4.7.14 | `VALUE`, `ENUM` |
| `getQuery` | 4.7.12 | `ENUM` |
| `getQueryParameter` | 4.7.12, 6.23 | `ENUM`, `OPERATION` |
| `getSyncParameter` | 4.7.14, 6.39 | `ENUM`, `OPERATION` |
| `isQuery` | 4.7.12 | none |
| `isSync` | 4.7.14 | none |
| `waitSync` | 4.7.14, 6.15 | `VALUE`, `OPERATION` |

### Transform feedback

| Operation | Section | Errors |
| --- | --- | --- |
| `beginTransformFeedback` | 4.7.15, 6.3 | `ENUM`, `OPERATION` |
| `bindTransformFeedback` | 4.7.15, 6.46 | `ENUM`, `OPERATION` |
| `createTransformFeedback` | 4.7.15 | none |
| `deleteTransformFeedback` | 4.7.15 | `OPERATION` |
| `endTransformFeedback` | 4.7.15 | `OPERATION` |
| `getTransformFeedbackVarying` | 4.7.15, 6.20 | `VALUE`, `OPERATION` |
| `isTransformFeedback` | 4.7.15 | none |
| `pauseTransformFeedback` | 4.7.15 | `OPERATION` |
| `resumeTransformFeedback` | 4.7.15 | `OPERATION` |
| `transformFeedbackVaryings` | 4.7.15 | `VALUE`, `ENUM`, `OPERATION` |

### Extensions

Some extensions above are only for WebGL 1, because WebGL 2 has what they bring. These operations are only for WebGL 2.

| Operation | Extension | Errors |
| --- | --- | --- |
| `queryCounterEXT` | `EXT_disjoint_timer_query_webgl2` | `ENUM`, `OPERATION` |
| `blendEquationiOES` | `OES_draw_buffers_indexed` | `VALUE`, `ENUM` |
| `blendEquationSeparateiOES` | `OES_draw_buffers_indexed` | `VALUE`, `ENUM` |
| `blendFunciOES` | `OES_draw_buffers_indexed` | `VALUE`, `ENUM`, `OPERATION` |
| `blendFuncSeparateiOES` | `OES_draw_buffers_indexed` | `VALUE`, `ENUM`, `OPERATION` |
| `colorMaskiOES` | `OES_draw_buffers_indexed` | `VALUE` |
| `disableiOES` | `OES_draw_buffers_indexed` | `VALUE`, `ENUM` |
| `enableiOES` | `OES_draw_buffers_indexed` | `VALUE`, `ENUM` |

### What has new rules and the same errors

Besides their rows above, these parts of the WebGL 2.0 specification say something about operations of WebGL 1. What
holds for `uniform1fv` and `uniformMatrix2fv` holds for all functions of their kind: they can read from the middle of a
list, and matrices can be transposed.

| Operation | Section |
| --- | --- |
| `bindBuffer` | 4.7.1, 6.1 |
| `bindFramebuffer` | 4.7.1 |
| `bindTexture` | 4.7.1 |
| `blendColor` | 6.45 |
| `bufferData` | 4.7.3, 6.3 |
| `bufferSubData` | 4.7.3, 6.3 |
| `checkFramebufferStatus` | 4.7.4, 6.8, 6.27, 6.34 |
| `compileShader` | 5.3, 6.11, 6.13, 6.24 to 6.26 |
| `compressedTexImage2D` | 4.7.6, 6.37, 6.47 |
| `compressedTexSubImage2D` | 4.7.6 |
| `copyTexImage2D` | 4.7.6 |
| `copyTexSubImage2D` | 4.7.6 |
| `drawArrays` | 4.7.9, 6.3, 6.4, 6.6, 6.7, 6.12, 6.21, 6.22, 6.31 to 6.33 |
| `drawElements` | 4.7.9, 6.3, 6.4, 6.6, 6.7, 6.12, 6.18, 6.21, 6.22, 6.31, 6.33 |
| `enable` | 6.18 |
| `framebufferTexture2D` | 4.7.4 |
| `generateMipmap` | 4.7.6, 6.41 |
| `getActiveAttrib` | 6.20 |
| `getActiveUniform` | 6.20 |
| `getAttribLocation` | 6.20 |
| `getBufferParameter` | 4.7.3, 6.14 |
| `getFramebufferAttachmentParameter` | 4.7.4 |
| `getParameter` | 4.7.2, 6.4, 6.5, 6.38 |
| `getProgramParameter` | 4.7.7, 6.5, 6.9 |
| `getRenderbufferParameter` | 4.7.5 |
| `getSupportedExtensions` | 2, 6.43 |
| `getTexParameter` | 4.7.6, 6.19 |
| `getUniform` | 4.7.8 |
| `getUniformLocation` | 6.20 |
| `getVertexAttrib` | 4.7.8 |
| `linkProgram` | 6.17, 6.28 |
| `pixelStorei` | 4.7.2 |
| `readPixels` | 4.7.10, 6.3, 6.36 |
| `renderbufferStorage` | 4.7.5 |
| `texImage2D` | 4.7.6, 6.30, 6.35, 6.36 |
| `texParameterf` | 4.7.6, 6.19, 6.44 |
| `texParameteri` | 4.7.6, 6.19, 6.44 |
| `texSubImage2D` | 4.7.6, 6.30, 6.35, 6.36 |
| `uniform1fv` | 4.7.8 |
| `uniformMatrix2fv` | 4.7.8 |
