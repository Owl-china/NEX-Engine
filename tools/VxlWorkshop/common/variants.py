"""File identity for alternative fittings on a single chassis."""
GRIZZLY = {'legacy':'Grizzly_V6','fans':'Grizzly_V7_Fans','fuel':'Grizzly_V7_Fuel','drums':'Grizzly_V7_FuelXL',
           'mounted':'Grizzly_V8','air':'Grizzly_V8_Fans'}

def grizzly_id(job):
    return GRIZZLY[job.get('edition','legacy')]
