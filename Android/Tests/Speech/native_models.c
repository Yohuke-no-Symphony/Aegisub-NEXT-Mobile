// Execute the same exported functions as Shared/Engine/SpeechNative.cs against the APK's ARM64 libraries.
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef int (*progress_fn)(void *, int, int);
typedef void (*speech_fn)(void *, int64_t, int64_t, const char *);
typedef void (*speaker_fn)(void *, int, float, float, float);

void *an_whisper_open(const char *, int);
void an_whisper_close(void *);
int an_multilingual(void *);
int an_transcribe(void *, const float *, int, const char *, void *, progress_fn, speech_fn);
const void *an_encoder_open(const char *);
void an_encoder_close(const void *);
int an_embed(const void *, const float *, int, float *);
const void *an_diarizer_open(const char *, const char *);
void an_diarizer_close(const void *);
int an_segment(const void *, const float *, int, void *, progress_fn, speaker_fn);
const void *an_vox_open(const char *, const char *);
void an_vox_close(const void *);
int an_enroll(const void *, const float *, int);
int an_isolate(const void *, const float *, int, float *);

static void require(int success, const char *step)
{
    if (!success)
    {
        fprintf(stderr, "Speech test failed at %s\n", step);
        exit(EXIT_FAILURE);
    }
}

static double energy(const float *samples, int count)
{
    double sum = 0;
    for (int i = 0; i < count; ++i)
    {
        require(isfinite(samples[i]), "finite model output");
        sum += (double)samples[i] * samples[i];
    }
    return sum / count;
}

static int progress(void *state, int done, int total)
{
    (void)state;
    (void)done;
    (void)total;
    return 0;
}

static void speaker(void *state, int id, float start, float end, float confidence)
{
    require(id >= 0 && start >= 0 && end > start && isfinite(end) && isfinite(confidence), "speaker timing");
    ++*(int *)state;
}

static void transcription(void *state, int64_t start, int64_t end, const char *text)
{
    require(start >= 0 && end > start && text != NULL, "transcript timing");
    if (strstr(text, "country") != NULL)
    {
        *(int *)state = 1;
    }
}

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    FILE *input = fopen("jfk.s16", "rb");
    require(input && fseek(input, 0, SEEK_END) == 0, "read PCM");
    const int count = (int)(ftell(input) / sizeof(int16_t));
    require(count > 0, "nonempty fixture");
    rewind(input);
    float *samples = calloc(count, sizeof(float));
    require(samples != NULL, "PCM allocation");
    for (int i = 0; i < count; ++i)
    {
        int16_t value;
        require(fread(&value, sizeof(value), 1, input) == 1, "read sample");
        samples[i] = value / 32768.f;
    }
    fclose(input);

    const void *diarizer = an_diarizer_open("model.onnx", "embedding.onnx");
    require(diarizer != NULL, "open pyannote");
    int turns = 0;
    int status = an_segment(diarizer, samples, count, &turns, progress, speaker);
    an_diarizer_close(diarizer);
    require(status == 0 && turns > 0, "segment speech");
    printf("CPU pyannote turns=%d\n", turns);

    const void *encoder = an_encoder_open("embedding.onnx");
    require(encoder && an_embed(encoder, NULL, 0, NULL) == 192, "CAM++ dimension");
    float vector[192];
    int dimension = an_embed(encoder, samples, count, vector);
    an_encoder_close(encoder);
    require(dimension == 192 && energy(vector, dimension) > 0, "voice embedding");
    printf("CPU CAM++ dimensions=%d\n", dimension);

    float *isolated = calloc(count, sizeof(float));
    const void *vox = an_vox_open("voxlock_enroll.onnx", "voxlock_chunk.onnx");
    require(vox && isolated, "open VoxLock");
    require(an_enroll(vox, samples, count) == 0, "enroll reference");
    status = an_isolate(vox, samples, count, isolated);
    an_vox_close(vox);
    require(status == 0 && energy(isolated, count) > 1e-6, "isolate speech");
    printf("CPU VoxLock samples=%d rms=%.6f\n", count, sqrt(energy(isolated, count)));
    free(isolated);

    void *whisper = an_whisper_open("ggml-large-v3-q5_0.bin", 0);
    require(whisper && an_multilingual(whisper), "open multilingual Whisper");
    int found = 0;
    status = an_transcribe(whisper, samples, count, "en", &found, progress, transcription);
    an_whisper_close(whisper);
    free(samples);
    require(status == 0 && found, "JFK transcript");
    puts("CPU Whisper recognized expected keyword");
    return EXIT_SUCCESS;
}
