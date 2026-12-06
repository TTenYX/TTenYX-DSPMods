"""Run only the private validator's managed smoke test under Unity's Mono DLL.

No DSPGAME process, Unity engine, save, mod loader or gameplay code is started.
"""
import ctypes as c
import os
from pathlib import Path
import sys


def run(game, core, mod, probe):
    mono_home = game / 'MonoBleedingEdge'
    managed = game / 'DSPGAME_Data' / 'Managed'
    native = mono_home / 'EmbedRuntime'
    with os.add_dll_directory(str(native)):
        mono = c.CDLL(str(native / 'mono-2.0-bdwgc.dll'))

        def api(name, result=c.c_void_p, *args):
            func = getattr(mono, name)
            func.restype, func.argtypes = result, args
            return func

        b, p, i = c.c_char_p, c.c_void_p, c.c_int
        enc = lambda path: str(path).encode('utf-8')
        api('mono_set_dirs', None, b, b)(enc(managed), enc(mono_home / 'etc'))
        api('mono_set_assemblies_path', None, b)(enc(os.pathsep.join(map(str, (managed, core, mod.parent)))))
        api('mono_config_parse', None, b)(None)
        domain = api('mono_jit_init_version', p, b, b)(b'AutoMinerOffline', b'v4.0.30319')
        if not domain:
            raise RuntimeError('Mono initialization failed')
        try:
            load = api('mono_domain_assembly_open', p, p, b)
            for path in (managed / 'Assembly-CSharp.dll', mod):
                if not load(domain, enc(path)):
                    raise RuntimeError(f'Cannot load {path}')
            assembly = load(domain, enc(probe))
            if not assembly:
                raise RuntimeError('Cannot load the offline probe')
            image = api('mono_assembly_get_image', p, p)(assembly)
            klass = api('mono_class_from_name', p, p, b, b)(image, b'', b'Probe')
            method = api('mono_class_get_method_from_name', p, p, b, i)(klass, b'Run', 0)
            exc = p()
            boxed = api('mono_runtime_invoke', p, p, p, p, c.POINTER(p))(method, None, None, c.byref(exc))
            if exc or not boxed:
                raise RuntimeError('Offline managed invocation failed')
            val = api('mono_object_unbox', p, p)(boxed)
            return c.cast(val, c.POINTER(i)).contents.value
        finally:
            api('mono_jit_cleanup', None, p)(domain)


if __name__ == '__main__':
    try:
        sys.exit(run(*(Path(arg).resolve(strict=True) for arg in sys.argv[1:])))
    except Exception as error:
        print(error, file=sys.stderr)
        sys.exit(1)
