int failures = 0;
foreach (var (name, run) in new (string, Action)[]
{
    ("Troll", PerfHotpath.TrollCases.Run),
    ("Deadlands", PerfHotpath.DeadlandsCases.Run),
    ("Recruitment + Tower", PerfHotpath.RecruitmentCases.Run),
    ("Runtime", PerfHotpath.RuntimeCases.Run),
    ("Cadence", PerfHotpath.CadenceCases.Run),
    ("Scale", PerfHotpath.ScaleCases.Run),
    ("Follow", PerfHotpath.FollowCases.Run),
    ("Chase", PerfHotpath.ChaseCases.Run),
})
{
    try { run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {name} — {e}"); }
}
return failures == 0 ? 0 : 1;
