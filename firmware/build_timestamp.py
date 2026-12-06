Import("env")
import time
env.Append(CPPDEFINES=[("AIRQ_BUILD_EPOCH", int(time.time()))])
