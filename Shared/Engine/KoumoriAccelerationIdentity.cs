namespace AegiNext.Mobile.Engine;

internal sealed record KoumoriAccelerationIdentity(
    string Platform,
    string Backend,
    string DeviceIdentity,
    string ModelManifestSha256,
    string EncoderSha256,
    string OrtVersion,
    string RuntimeIdentity,
    string Configuration,
    bool RequireFullEncoderOffload);
