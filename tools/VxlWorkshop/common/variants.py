"""File identity for alternative fittings on a single chassis."""
GRIZZLY = {'legacy':'Grizzly_V6','fans':'Grizzly_V7_Fans','fuel':'Grizzly_V7_Fuel','drums':'Grizzly_V7_FuelXL',
           'mounted':'Grizzly_V8','air':'Grizzly_V8_Fans'}

def miner_id(job):
    return {'glass':'Chrono_Miner_01','c062':'Chrono_Miner_02'}[job.get('head','glass')]

def grizzly_id(job):
    return GRIZZLY[job.get('edition','legacy')]
