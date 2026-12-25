Add-Type -Path /tmp/scratchpad/head/LiteDB.dll
$db=[LiteDB.LiteDatabase]::new("/tmp/scratchpad/db/ul6.db"); $c=$db.GetCollection("u")
foreach($i in 5,175928847299117063,1234567890123456789){ $d=$c.FindById([LiteDB.BsonValue]::new([double]$i)); $l=$c.FindById([LiteDB.BsonValue]::new([long]$i)); "$i double=$($null -ne $d) long=$($null -ne $l)" }
$db.Dispose()
