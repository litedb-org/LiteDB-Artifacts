# After the advised chmod on a database of the two-file mode with a -readers directory: checkpoints and other modes. "control" = chmod of files only
. /work/out6/b/lib.sh; L="shared one file=false"
for k in control advised; do new ad 41001:41000 2770; as 41001 41000 dwrite $T/ad/x.db >/dev/null; chmod 660 $T/ad/x.db; as 41001 41000 killread $T/ad/x.db "$L" w >/dev/null 2>&1; chmod 600 $T/ad/x.db-lock
if [ $k = advised ]; then sh -c "chmod 660 '$T/ad/x.db'* '$T/ad/x-log.db'"; else find $T/ad -maxdepth 1 -type f -exec chmod 660 {} +; fi
echo "== $k"; for i in 1 2 3; do echo "two-file ckpt: $(as 41002 41000 ckpt $T/ad/x.db "$L" | cut -c1-200)"; done; echo "read-only two-file: $(as 41002 41000 read $T/ad/x.db "$L" | cut -c1-200)"
echo "Direct: $(as 41001 41000 dwrite $T/ad/x.db | cut -c1-250)"; echo "default: $(as 41002 41000 write $T/ad/x.db | cut -c1-250)"; ls $T/ad | tr '\n' ' '; echo; done
