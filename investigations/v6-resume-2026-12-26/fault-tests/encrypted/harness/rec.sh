#!/bin/bash
# rec.sh scenario
d=/tmp/ft/w/$1; rm -rf $d; mkdir -p $d; FI_DIR=$d FI_TRACE=/tmp/ft/w/$1.trace LD_PRELOAD=/tmp/ft/shim.so /opt/dn/dotnet /tmp/ft/bin/h.dll work $1 $d; echo "exit $?"
