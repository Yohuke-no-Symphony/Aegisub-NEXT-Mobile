#ifndef AEGINEXT_ENGINE_H
#define AEGINEXT_ENGINE_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct AegiNextBuffer {
    uint8_t *data;
    size_t length;
} AegiNextBuffer;

/*
 * All calls returning int32_t return zero on success. When a result buffer
 * is accepted, a nonzero status may supply a UTF-8 error message.
 * A returned result remains valid until aegnext_buffer_release, which
 * clears the buffer fields. Pass a fresh result for each call.
 * A single session may be shared across threads. Results are snapshots.
 */
uint32_t aegnext_abi_version(void);
int32_t aegnext_session_create(uint64_t *session);
void aegnext_session_release(uint64_t session);
int32_t aegnext_session_open(uint64_t session, const uint8_t *bytes, size_t length, AegiNextBuffer *result);
int32_t aegnext_session_save(uint64_t session, AegiNextBuffer *result);
/* The UTF-8 path identifies the logical project. The synchronous writer returns
 * zero after replacing the document. Bytes are borrowed for that call only. */
int32_t aegnext_session_overwrite_document(uint64_t session, const uint8_t *path, size_t path_length,
    void *context, int32_t (*write_document)(void *, const uint8_t *, size_t), AegiNextBuffer *result);
int32_t aegnext_session_commit_resources(uint64_t session, uint64_t preparation, AegiNextBuffer *result);
int32_t aegnext_session_query(uint64_t session, const uint8_t *json, size_t length, AegiNextBuffer *result);
int32_t aegnext_session_command(uint64_t session, const uint8_t *json, size_t length, AegiNextBuffer *result);
/* Returns 1 when the shared desktop renderer is linked and 0 otherwise. */
int32_t aegnext_renderer_available(void);
/*
 * Render request JSON has time:{numerator,denominator}, optionally
 * projectDirectory (absolute) and trackId or ids. On success the result is
 * tightly packed, top-down premultiplied sRGB BGRA8 at project dimensions.
 * Supply both previewWidth and previewHeight to render an SDR preview at the
 * requested dimensions and 203-nit reference white. An empty preview has
 * length zero. Release each result with aegnext_buffer_release.
 */
int32_t aegnext_session_render(uint64_t session, const uint8_t *json, size_t length, AegiNextBuffer *result);
/* Analyze little-endian mono Float32 PCM on a 16 kHz sample grid.
 * Paths are UTF-8 and NUL-terminated. Optional callbacks may run on worker
 * threads until this call returns. Status 2 indicates cancellation.
 * Success returns UTF-8 JSON with modelId, sampleRate, segments and boundaries.
 */
int32_t aegnext_koumori_analyze(const char *model_directory, const char *pcm_path, int64_t sample_count,
    void *context, int32_t (*is_cancelled)(void *), void (*progress)(void *, double), AegiNextBuffer *result);
/* External encoder callbacks own an opaque model until release. Input and output
 * are contiguous Float32 [1,80,3000] and [1,1500,768]. On error, the callback can
 * write a NUL-terminated UTF-8 message into the supplied error buffer.
 */
typedef int32_t (*AegiNextKoumoriEncoderCreate)(const char *model_directory, int32_t diagnostics,
    void **encoder, char *error, size_t error_capacity);
typedef int32_t (*AegiNextKoumoriEncoderEncode)(void *encoder, const float *mel, size_t mel_count,
    float *hidden, size_t hidden_count, char *error, size_t error_capacity);
typedef void (*AegiNextKoumoriEncoderRelease)(void *encoder);
/* Analysis sessions reuse a verified model independently of the media.
 * Backend: 0 automatic, 1 CPU, 2 Core ML (CPU+ANE), 3 QNN, 4 NNAPI,
 * 5 Core ML (CPU+GPU), 6 native Core ML (CPU+ANE).
 * Optional paths configure compiled-model and encoder-variant directories.
 * Device identity describes the hardware model and operating system build.
 * The analysis result may also contain backend, fallbackReason and timing diagnostics.
 */
int32_t aegnext_koumori_session_create(int32_t backend, const char *cache_directory, const char *variant_directory,
    const char *device_identity, int32_t diagnostics, int32_t require_full_offload,
    AegiNextKoumoriEncoderCreate create_encoder, AegiNextKoumoriEncoderEncode encode,
    AegiNextKoumoriEncoderRelease release_encoder, uint64_t *session);
void aegnext_koumori_session_release(uint64_t session);
void aegnext_koumori_session_release_idle(uint64_t session);
int32_t aegnext_koumori_session_analyze(uint64_t session, const char *model_directory, const char *pcm_path, int64_t sample_count,
    void *context, int32_t (*is_cancelled)(void *), void (*progress)(void *, double), AegiNextBuffer *result);
/* Synchronous UTF-8 speech model and inference request. Callbacks are borrowed until return. */
int32_t aegnext_speech_execute(const char *root, const uint8_t *request, size_t length, void *context,
    int32_t (*is_cancelled)(void *), void (*progress)(void *, double), AegiNextBuffer *result);
void aegnext_buffer_release(AegiNextBuffer *result);

#ifdef __cplusplus
}
#endif

#endif
