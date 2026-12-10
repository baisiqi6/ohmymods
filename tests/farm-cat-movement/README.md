# Farm cat movement regression host

The console project links production movement, both native Mover goal prefixes,
the Cat lifecycle hooks and farm stocking. The stubs model native goal writes and
the Cat FSM's queued transition ordering. The suite does not load Unity.

Coverage includes immediate goal admission, moving coins, genuine versus
wall-protected fleeing, missing/crossed walls, bounded geometry refresh, blocked
return paths, safe position and rigidbody recovery, and exclusions for protected
cats and invalid world scopes. The steady-state and untracked-mover cases check
managed allocations in the console host, not allocations inside native Unity or
the IL2CPP/Harmony bridge.
