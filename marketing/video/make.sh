#!/bin/bash
# Сборка ролика: ./make.sh v1 36.2 0 35.55   (серия: ./make.sh s1 59 0 0 — голос из work/s1/voice.wav)   (имя, длительность, начало и конец голоса в work/all.mp3)
set -e
V=$1; DUR=$2; SS=$3; TO=$4
export NODE_PATH=${NODE_PATH:-/opt/npm-tools/node_modules}
N=$(python3 -c "print(round($DUR*30))")
python3 build.py $V
cp scene_built.html work/${V}_scene.html
rm -rf frames && mkdir frames
H=$((N/2))
node render.js frames 30 0 $H & node render.js frames 30 $H $N; wait
python3 sfx2.py $V
if [ -f work/$V/voice.wav ]; then ffmpeg -v error -y -i work/$V/voice.wav -ar 48000 -ac 2 work/${V}_voice.wav
else ffmpeg -v error -y -i work/all.mp3 -ss $SS -to $TO -ar 48000 -ac 2 work/${V}_voice.wav; fi
ffmpeg -v error -y -framerate 30 -i frames/f%05d.jpg -i work/${V}_voice.wav -i work/${V}_sfx.wav \
  -filter_complex "[1:a]volume=1.6,apad[v];[2:a]volume=0.3[s];[v][s]amix=inputs=2:duration=longest:normalize=0,alimiter=limit=0.95[a]" \
  -map 0:v -map "[a]" -t $DUR -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -c:a aac -b:a 192k -movflags +faststart out/$V.mp4
echo "готово out/$V.mp4"
