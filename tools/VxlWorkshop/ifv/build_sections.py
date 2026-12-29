import parts,carcass,rolling,modules
def make(main=False):
    carcass.make()
    rolling.components(not main)
    modules.make()
    if not main:
        import front,recovery,cupola,battery,flank,back,undercarriage
        front.make();recovery.make();cupola.make();battery.make();flank.make();back.make();undercarriage.make()
    yield from parts.transformed()
