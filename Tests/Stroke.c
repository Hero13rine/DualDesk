// Synthetic one-pixel BGRX strokes and colored edges at the HD band dimensions.
#include <turbojpeg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#define W 2560
#define H 360
static unsigned char src[H][W][4], dst[H][W][4];
int main(void) {
    tjhandle enc=tjInitCompress(), dec=tjInitDecompress();
    if (!enc || !dec || TJPF_BGRX!=3 || TJSAMP_444!=0) return 1;
    unsigned char *jpeg=NULL;
    unsigned long size=0;
    for(int pass=0;pass<6;pass++){
        memset(src,255,sizeof(src));
        for(int y=0;y<H;y++) for(int x=0;x<W;x++){
            if((x+pass)%13==0 || (y+pass)%23==0){
                src[y][x][0]=(x/80)%2?190:0;
                src[y][x][1]=0;
                src[y][x][2]=(x/80)%3?0:160;
            }
        }
        if(tjCompress2(enc,(unsigned char*)src,W,W*4,H,3,&jpeg,&size,0,89,0) ||
           tjDecompress2(dec,jpeg,size,(unsigned char*)dst,W,W*4,H,3,0)) return 2;
        int ink=0,lost=0;
        for(int y=0;y<H;y++) for(int x=0;x<W;x++) if(src[y][x][1]==0){
            ink++;
            if(dst[y][x][1]>=128) lost++;
        }
        printf("offset %d: %d/%d strokes retained, %lu bytes\n",pass,ink-lost,ink,size);
        if(lost) return 3;
    }
    tjFree(jpeg);
    tjDestroy(enc);tjDestroy(dec);
}
