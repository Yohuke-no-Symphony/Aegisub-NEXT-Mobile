namespace AegiNext.Mobile.KoumoriSession.Tests;

internal sealed class KoumoriSessionFixtureFactAttribute : FactAttribute
{
    public KoumoriSessionFixtureFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KOUMORI_GENERATION_SNAP_FIXTURE")))
        {
            Skip = "Set KOUMORI_GENERATION_SNAP_FIXTURE to the training repository's synthetic generation/snap fixture.";
        }
    }
}
