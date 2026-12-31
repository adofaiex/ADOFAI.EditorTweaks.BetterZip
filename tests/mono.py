"""Host Interop.exe in the game's Mono runtime, in this process only."""
import ctypes as ct
import os
from pathlib import Path
import sys

game = Path(sys.argv[1])
managed = game / "A Dance of Fire and Ice_Data" / "Managed"
mono = game / "MonoBleedingEdge"
runtime = mono / "EmbedRuntime"
pointer, string, integer = ct.c_void_p, ct.c_char_p, ct.c_int

with os.add_dll_directory(str(runtime)):
    lib = ct.CDLL(str(runtime / "mono-2.0-bdwgc.dll"))

    def call(name, result, types, *args):
        function = getattr(lib, "mono_" + name)
        function.argtypes = types
        function.restype = result
        return function(*args)

    paths = [managed, managed / "UnityModManager", Path.cwd(), Path.cwd() / "mod"]
    args = (string * 2)(str(Path("Interop.exe").resolve()).encode(), str(managed).encode())
    call("set_dirs", None, [string, string], str(managed).encode(), str(mono / "etc").encode())
    call("set_assemblies_path", None, [string], os.pathsep.join(map(str, paths)).encode())
    call("config_parse", None, [string], None)
    domain = call("jit_init_version", pointer, [string, string], b"Interop", b"v4.0.30319")
    if not domain:
        raise RuntimeError("Cannot initialize the game Mono runtime")
    try:
        assembly = call("domain_assembly_open", pointer, [pointer, string], domain, args[0])
        if not assembly:
            raise RuntimeError("Cannot load Interop.exe")
        code = call("jit_exec", integer, [pointer, pointer, integer, ct.POINTER(string)],
                    domain, assembly, 2, args)
    finally:
        call("jit_cleanup", None, [pointer], domain)
    sys.exit(code)
