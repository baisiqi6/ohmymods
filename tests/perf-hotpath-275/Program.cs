extern alias FarmCatFixture;
extern alias ClothFixture;

int failures = 0;
foreach (var (name, run) in new (string, Action)[]
{
    ("Batch 1C frame scope", PerfHotpath.ScopeCases.Run),
    ("Batch 1C HeavyShield shop", HeavyShieldCases.ShopCaches),
    ("Batch 1C HeavyShield ownership", HeavyShieldCases.RuntimeOwnership),
    ("Batch 1D entity registry", PerfHotpath.RegistryCases.Run),
    ("Samurai startup isolation", PerfHotpath.StartupCases.Run),
    ("Batch 1E HeavyShield troll ingress", HeavyShieldCases.TrollIntentIngress),
    ("Batch 1F FarmCat pending", FarmCatFixture::Batch1EF.Cases.FarmCatPending),
    ("Batch 1F Cloth bulk clear", ClothFixture::Batch1EF.ClothCases.Run),
    ("Troll", PerfHotpath.TrollCases.Run),
    ("Deadlands", PerfHotpath.DeadlandsCases.Run),
    ("Recruitment + Tower", PerfHotpath.RecruitmentCases.Run),
    ("Runtime", PerfHotpath.RuntimeCases.Run),
    ("Cadence", PerfHotpath.CadenceCases.Run),
    ("Scale", PerfHotpath.ScaleCases.Run),
    ("Follow", PerfHotpath.FollowCases.Run),
    ("Chase", PerfHotpath.ChaseCases.Run),
    ("Spatial", PerfHotpath.SpatialCases.Run),
})
{
    try { run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {name} — {e}"); }
}
return failures == 0 ? 0 : 1;
