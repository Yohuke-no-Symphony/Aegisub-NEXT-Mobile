#include "whisper.h"
#include "c-api.h"
#include <algorithm>
#include <cstring>
#include <memory>

using progress_fn = int (*)(void *, int, int);
using speech_fn = void (*)(void *, int64_t, int64_t, const char *);
using speaker_fn = void (*)(void *, int, float, float, float);

struct observer {
    void *state;
    progress_fn report;
};

extern "C" {
whisper_context *an_whisper_open(const char *path, int gpu) {
    auto params = whisper_context_default_params();
    params.use_gpu = gpu == 1;
    params.use_coreml = gpu == 2;
    return whisper_init_from_file_with_params(path, params);
}

void an_whisper_close(whisper_context *ctx) { whisper_free(ctx); }
int an_multilingual(whisper_context *ctx) { return whisper_is_multilingual(ctx); }

int an_transcribe(whisper_context *ctx, const float *samples, int n, const char *language,
                  void *state, progress_fn report, speech_fn segment) {
    if (strcmp(language, "auto") != 0 && whisper_lang_id(language) < 0) return -2;
    observer data{state, report};
    auto p = whisper_full_default_params(WHISPER_SAMPLING_GREEDY);
    p.language = language;
    p.print_realtime = p.print_progress = p.print_timestamps = p.print_special = false;
    p.no_context = true;
    p.progress_callback_user_data = p.abort_callback_user_data = &data;
    p.progress_callback = [](whisper_context *, whisper_state *, int percent, void *arg) {
        auto *o = static_cast<observer *>(arg);
        o->report(o->state, percent, 100);
    };
    p.abort_callback = [](void *arg) {
        auto *o = static_cast<observer *>(arg);
        return o->report(o->state, 0, 0) != 0;
    };
    if (whisper_full(ctx, p, samples, n) != 0) return -1;
    for (int i = 0; i < whisper_full_n_segments(ctx); ++i)
        segment(state, whisper_full_get_segment_t0(ctx, i), whisper_full_get_segment_t1(ctx, i),
                whisper_full_get_segment_text(ctx, i));
    return 0;
}

const SherpaOnnxSpeakerEmbeddingExtractor *an_encoder_open(const char *model) {
    SherpaOnnxSpeakerEmbeddingExtractorConfig config{model, 2, 0, "cpu"};
    return SherpaOnnxCreateSpeakerEmbeddingExtractor(&config);
}
void an_encoder_close(const SherpaOnnxSpeakerEmbeddingExtractor *p) { SherpaOnnxDestroySpeakerEmbeddingExtractor(p); }
int an_embed(const SherpaOnnxSpeakerEmbeddingExtractor *p, const float *samples, int n, float *out) {
    const int size = SherpaOnnxSpeakerEmbeddingExtractorDim(p);
    if (!out) return size;
    auto *stream = SherpaOnnxSpeakerEmbeddingExtractorCreateStream(p);
    if (!stream) return -1;
    SherpaOnnxOnlineStreamAcceptWaveform(stream, 16000, samples, n);
    SherpaOnnxOnlineStreamInputFinished(stream);
    const float *v = SherpaOnnxSpeakerEmbeddingExtractorIsReady(p, stream)
        ? SherpaOnnxSpeakerEmbeddingExtractorComputeEmbedding(p, stream) : nullptr;
    if (v) {
        std::copy_n(v, size, out);
        SherpaOnnxSpeakerEmbeddingExtractorDestroyEmbedding(v);
    }
    SherpaOnnxDestroyOnlineStream(stream);
    return v ? size : 0;
}

const SherpaOnnxOfflineSpeakerDiarization *an_diarizer_open(const char *segmentation, const char *embedding) {
    SherpaOnnxOfflineSpeakerDiarizationConfig c{};
    c.segmentation.pyannote.model = segmentation;
    c.segmentation.num_threads = 2;
    c.segmentation.provider = "cpu";
    c.embedding = {embedding, 2, 0, "cpu"};
    c.clustering = {-1, 0.5f, 1};
    c.min_duration_on = 0.3f;
    c.min_duration_off = 0.5f;
    return SherpaOnnxCreateOfflineSpeakerDiarization(&c);
}
void an_diarizer_close(const SherpaOnnxOfflineSpeakerDiarization *p) { SherpaOnnxDestroyOfflineSpeakerDiarization(p); }
int an_segment(const SherpaOnnxOfflineSpeakerDiarization *p, const float *samples, int n,
               void *state, progress_fn report, speaker_fn segment) {
    observer data{state, report};
    auto *r = SherpaOnnxOfflineSpeakerDiarizationProcessWithCallback(p, samples, n,
        [](int done, int total, void *arg) {
            auto *o = static_cast<observer *>(arg);
            return o->report(o->state, done, total);
        }, &data);
    if (!r) return -1;
    const int count = SherpaOnnxOfflineSpeakerDiarizationResultGetNumSegments(r);
    const auto *rows = SherpaOnnxOfflineSpeakerDiarizationResultSortByStartTime(r);
    if (rows) {
        for (int i = 0; i < count; ++i)
            segment(state, rows[i].speaker, rows[i].start, rows[i].end, rows[i].confidence);
        SherpaOnnxOfflineSpeakerDiarizationDestroySegment(rows);
    }
    SherpaOnnxOfflineSpeakerDiarizationDestroyResult(r);
    return rows || count == 0 ? 0 : -1;
}

const SherpaOnnxOfflineSpeechDenoiser *an_vox_open(const char *enroll, const char *chunk) {
    SherpaOnnxOfflineSpeechDenoiserConfig c{};
    c.model.voxlock = {enroll, chunk, nullptr};
    c.model.provider = "cpu";
    c.model.num_threads = 2;
    return SherpaOnnxCreateOfflineSpeechDenoiser(&c);
}
void an_vox_close(const SherpaOnnxOfflineSpeechDenoiser *p) { SherpaOnnxDestroyOfflineSpeechDenoiser(p); }
int an_enroll(const SherpaOnnxOfflineSpeechDenoiser *p, const float *samples, int n) {
    return SherpaOnnxOfflineSpeechDenoiserSetVoiceSample(p, samples, n, 16000);
}
int an_isolate(const SherpaOnnxOfflineSpeechDenoiser *p, const float *samples, int n, float *out) {
    auto *a = SherpaOnnxOfflineSpeechDenoiserRun(p, samples, n, 16000);
    if (!a) return -1;
    bool ok = a->sample_rate == 16000 && a->n == n && a->samples;
    if (ok) std::copy_n(a->samples, n, out);
    SherpaOnnxDestroyDenoisedAudio(a);
    return ok ? 0 : -1;
}
}
