#include <wels/codec_api.h>
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <memory>
#include <vector>

namespace
{
struct Encoder
{
    ISVCEncoder* codec = nullptr;
    bool initialized = false;
    SSourcePicture picture{};
    std::vector<uint8_t> pixels, sps, pps, sample;
    int red = 47, green = 157, blue = 16, cbRed = -26, cbGreen = -86, crGreen = -102, crBlue = -10;

    ~Encoder()
    {
        if (codec)
        {
            if (initialized)
            {
                codec->Uninitialize();
            }
            WelsDestroySVCEncoder(codec);
        }
    }

    bool ReadNals(const SFrameBSInfo& frame)
    {
        sample.clear();
        for (int layer = 0; layer < frame.iLayerNum; ++layer)
        {
            const auto& data = frame.sLayerInfo[layer];
            auto bytes = data.pBsBuf;
            for (int n = 0; n < data.iNalCount; ++n)
            {
                const int length = data.pNalLengthInByte[n];
                if (length < 4 || bytes[0] != 0 || bytes[1] != 0)
                {
                    return false;
                }
                const int prefix = bytes[2] == 1 ? 3 : 4;
                if (length <= prefix || (prefix == 4 && (bytes[2] != 0 || bytes[3] != 1)))
                {
                    return false;
                }
                const int type = bytes[prefix] & 31;
                if (type == 7 || type == 8)
                {
                    auto& parameterSet = type == 7 ? sps : pps;
                    parameterSet.assign(bytes, bytes + length);
                }
                else
                {
                    sample.insert(sample.end(), bytes, bytes + length);
                }
                bytes += length;
            }
        }
        return true;
    }

    uint8_t Luma(const uint8_t* rgba) const
    {
        return static_cast<uint8_t>(16 + ((red * rgba[0] + green * rgba[1] + blue * rgba[2] + 128) >> 8));
    }

    void Convert(const uint8_t* rgba, int rowStride, int pixelStride)
    {
        const int width = picture.iPicWidth;
        const int height = picture.iPicHeight;
        for (int y = 0; y < height; y += 2)
        {
            auto a = rgba + static_cast<size_t>(y) * rowStride;
            auto b = a + rowStride;
            auto top = picture.pData[0] + static_cast<size_t>(y) * width;
            auto bottom = top + width;
            auto u = picture.pData[1] + static_cast<size_t>(y / 2) * (width / 2);
            auto v = picture.pData[2] + static_cast<size_t>(y / 2) * (width / 2);
            for (int x = 0; x < width; x += 2)
            {
                auto a1 = a + pixelStride;
                auto b1 = b + pixelStride;
                top[x] = Luma(a);
                top[x + 1] = Luma(a1);
                bottom[x] = Luma(b);
                bottom[x + 1] = Luma(b1);
                const int r = a[0] + a1[0] + b[0] + b1[0];
                const int g = a[1] + a1[1] + b[1] + b1[1];
                const int bl = a[2] + a1[2] + b[2] + b1[2];
                u[x / 2] = static_cast<uint8_t>(128 + ((cbRed * r + cbGreen * g + 112 * bl + 512) >> 10));
                v[x / 2] = static_cast<uint8_t>(128 + ((112 * r + crGreen * g + crBlue * bl + 512) >> 10));
                a += 2 * pixelStride;
                b += 2 * pixelStride;
            }
        }
    }
};
}

#define AVC_API extern "C" __attribute__((visibility("default")))

AVC_API void* aegi_avc_open(int width, int height, int bitrate, float rate, int standard)
{
    if (width <= 0 || height <= 0 || (width & 1) || (height & 1) || bitrate <= 0 || !std::isfinite(rate))
    {
        return nullptr;
    }
    try
    {
        std::unique_ptr<Encoder> encoder(new Encoder());
        if (WelsCreateSVCEncoder(&encoder->codec) != 0)
        {
            return nullptr;
        }
        SEncParamExt config{};
        if (encoder->codec->GetDefaultParams(&config) != 0)
        {
            return nullptr;
        }
        config.iUsageType = CAMERA_VIDEO_REAL_TIME;
        config.iPicWidth = width;
        config.iPicHeight = height;
        config.iTargetBitrate = bitrate;
        config.iRCMode = RC_BITRATE_MODE;
        config.fMaxFrameRate = std::min(60.0f, std::max(1.0f, rate));
        config.iTemporalLayerNum = 1;
        config.iSpatialLayerNum = 1;
        config.iMultipleThreadIdc = 1;
        config.bEnableFrameSkip = false;
        config.uiIntraPeriod = static_cast<unsigned>(std::lround(config.fMaxFrameRate * 2));
        config.eSpsPpsIdStrategy = CONSTANT_ID;
        auto& layer = config.sSpatialLayers[0];
        layer.iVideoWidth = width;
        layer.iVideoHeight = height;
        layer.fFrameRate = config.fMaxFrameRate;
        layer.iSpatialBitrate = bitrate;
        layer.iMaxSpatialBitrate = bitrate;
        layer.uiProfileIdc = PRO_BASELINE;
        layer.sSliceArgument.uiSliceMode = SM_SINGLE_SLICE;
        layer.bVideoSignalTypePresent = true;
        layer.uiVideoFormat = 5;
        layer.bFullRange = false;
        layer.bColorDescriptionPresent = true;
        layer.uiColorPrimaries = standard == 6 ? 9 : standard == 2 ? 5 : standard == 4 ? 6 : 1;
        layer.uiTransferCharacteristics = standard == 6 ? 14 : standard == 4 ? 6 : 1;
        layer.uiColorMatrix = standard == 6 ? 9 : standard == 2 || standard == 4 ? 6 : 1;
        if (standard == 2 || standard == 4)
        {
            encoder->red = 66; encoder->green = 129; encoder->blue = 25;
            encoder->cbRed = -38; encoder->cbGreen = -74; encoder->crGreen = -94; encoder->crBlue = -18;
        }
        else if (standard == 6)
        {
            encoder->red = 58; encoder->green = 149; encoder->blue = 13;
            encoder->cbRed = -31; encoder->cbGreen = -81; encoder->crGreen = -103; encoder->crBlue = -9;
        }
        if (encoder->codec->InitializeExt(&config) != 0)
        {
            return nullptr;
        }
        encoder->initialized = true;
        const size_t area = static_cast<size_t>(width) * height;
        encoder->pixels.resize(area + area / 2);
        auto& pic = encoder->picture;
        pic.iColorFormat = videoFormatI420;
        pic.iPicWidth = width;
        pic.iPicHeight = height;
        pic.iStride[0] = width;
        pic.iStride[1] = pic.iStride[2] = width / 2;
        pic.pData[0] = encoder->pixels.data();
        pic.pData[1] = pic.pData[0] + area;
        pic.pData[2] = pic.pData[1] + area / 4;
        SFrameBSInfo headers{};
        if (encoder->codec->EncodeParameterSets(&headers) != 0 || !encoder->ReadNals(headers)
            || encoder->sps.empty() || encoder->pps.empty())
        {
            return nullptr;
        }
        return encoder.release();
    }
    catch (...)
    {
        return nullptr;
    }
}

AVC_API const uint8_t* aegi_avc_header(Encoder* encoder, int type, int* length)
{
    const auto& header = type == 7 ? encoder->sps : encoder->pps;
    *length = static_cast<int>(header.size());
    return header.data();
}

AVC_API const uint8_t* aegi_avc_encode(Encoder* encoder, const uint8_t* rgba, int bytes, int rowStride,
    int pixelStride, int64_t timeUs, int* size, int* keyFrame)
{
    const int64_t rowBytes = (static_cast<int64_t>(encoder->picture.iPicWidth) - 1) * pixelStride + 4;
    if (!rgba || pixelStride < 4 || rowStride < rowBytes
        || (static_cast<int64_t>(encoder->picture.iPicHeight) - 1) * rowStride + rowBytes > bytes)
    {
        return nullptr;
    }
    try
    {
        encoder->Convert(rgba, rowStride, pixelStride);
        encoder->picture.uiTimeStamp = timeUs / 1000;
        SFrameBSInfo frame{};
        if (encoder->codec->EncodeFrame(&encoder->picture, &frame) != 0 || !encoder->ReadNals(frame) || encoder->sample.empty())
        {
            return nullptr;
        }
        *size = static_cast<int>(encoder->sample.size());
        *keyFrame = frame.eFrameType == videoFrameTypeIDR ? 1 : 0;
        return encoder->sample.data();
    }
    catch (...)
    {
        return nullptr;
    }
}

AVC_API void aegi_avc_close(Encoder* encoder)
{
    delete encoder;
}
