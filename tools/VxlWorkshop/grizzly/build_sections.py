import parts, envelope
def make(main=False):
    if not main:
        import suspension,deck,chassis,crown,tower,armament,stores
    yield from parts.transformed()
