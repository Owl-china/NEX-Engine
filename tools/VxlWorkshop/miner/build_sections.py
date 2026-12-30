import parts
def make(main):
    from config import chrono
    import frame,rolling,tipper,portal,collector
    if chrono:
        import chronosphere as cockpit
    else:
        import cockpit
    for module in (frame,rolling,tipper,cockpit,portal,collector):module.primary()
    if not main:
        for module in (frame,rolling,tipper,cockpit,portal,collector):module.trim()
        import service
        service.fit()
    yield from parts.transformed()
