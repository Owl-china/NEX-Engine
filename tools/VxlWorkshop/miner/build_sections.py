import parts
def make(main):
    import frame,rolling,tipper,cockpit,portal,collector
    for module in (frame,rolling,tipper,cockpit,portal,collector):module.primary()
    if not main:
        for module in (frame,rolling,tipper,cockpit,portal,collector):module.trim()
        import service
        service.fit()
    yield from parts.transformed()
