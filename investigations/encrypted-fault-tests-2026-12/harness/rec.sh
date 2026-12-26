#!/bin/bash
# rec.sh scenario: run it once and record every file operation to $FT/w/<scenario>.trace
FT=${FT:?set FT to a work folder that build.sh filled}
d=$FT/w/$1; rm -rf $d; mkdir -p $d; FI_DIR=$d FI_TRACE=$FT/w/$1.trace LD_PRELOAD=$FT/shim.so dotnet $FT/bin/h.dll work $1 $d; echo "exit $?"
