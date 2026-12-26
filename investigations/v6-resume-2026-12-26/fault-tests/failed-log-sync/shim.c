#define _GNU_SOURCE
#include <dlfcn.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/uio.h>
#include <unistd.h>
typedef struct op{struct op*n;int trunc;off_t off;size_t len;char*d;}op;
typedef struct f{struct f*n;ino_t ino;char*s;size_t len;op*h,*t;}f;
static f*files;static char pre[4096];static pthread_mutex_t m=PTHREAD_MUTEX_INITIALIZER;long shim_writes;
static f*get(ino_t i){for(f*x=files;x;x=x->n)if(x->ino==i)return x;f*x=calloc(1,sizeof*x);x->ino=i;x->n=files;files=x;return x;}
static void rec(int fd,int tr,off_t off,const void*d,size_t len){
 if(!pre[0])return;char l[64],p[4096];sprintf(l,"/proc/self/fd/%d",fd);ssize_t r=readlink(l,p,4095);if(r<=0)return;p[r]=0;
 if(strncmp(p,pre,strlen(pre)))return;struct stat st;if(fstat(fd,&st)||!S_ISREG(st.st_mode))return;
 op*o=calloc(1,sizeof*o);o->trunc=tr;o->off=off;o->len=len;if(!tr){o->d=malloc(len);memcpy(o->d,d,len);}
 pthread_mutex_lock(&m);shim_writes++;f*x=get(st.st_ino);if(x->t)x->t->n=o;else x->h=o;x->t=o;pthread_mutex_unlock(&m);}
#define R(n) static __typeof__(&n) r; if(!r)r=dlsym(RTLD_NEXT,#n)
ssize_t pwrite(int fd,const void*b,size_t c,off_t o){R(pwrite);ssize_t x=r(fd,b,c,o);if(x>0)rec(fd,0,o,b,x);return x;}
ssize_t pwrite64(int fd,const void*b,size_t c,off_t o){R(pwrite64);ssize_t x=r(fd,b,c,o);if(x>0)rec(fd,0,o,b,x);return x;}
static void recv_(int fd,const struct iovec*v,int c,off_t o,ssize_t x){for(int i=0;i<c&&x>0;i++){size_t l=v[i].iov_len<x?v[i].iov_len:x;rec(fd,0,o,v[i].iov_base,l);o+=l;x-=l;}}
ssize_t pwritev(int fd,const struct iovec*v,int c,off_t o){R(pwritev);ssize_t x=r(fd,v,c,o);recv_(fd,v,c,o,x);return x;}
ssize_t pwritev64(int fd,const struct iovec*v,int c,off_t o){R(pwritev64);ssize_t x=r(fd,v,c,o);recv_(fd,v,c,o,x);return x;}
int ftruncate(int fd,off_t l){R(ftruncate);int x=r(fd,l);if(!x)rec(fd,1,l,0,0);return x;}
int ftruncate64(int fd,off_t l){R(ftruncate64);int x=r(fd,l);if(!x)rec(fd,1,l,0,0);return x;}
void shim_begin(const char*p){pthread_mutex_lock(&m);while(files){f*x=files;files=x->n;for(op*o=x->h;o;){op*n=o->n;free(o->d);free(o);o=n;}free(x->s);free(x);}strcpy(pre,p);pthread_mutex_unlock(&m);}
static void size(f*x,size_t l){x->s=realloc(x->s,l?l:1);if(l>x->len)memset(x->s+x->len,0,l-x->len);x->len=l;}
/* mode 0 ok; 1 drop all writes; 2 drop odd writes; 3 drop even */
int shim_sync(const char*p,int mode){struct stat st;if(stat(p,&st))return -1;pthread_mutex_lock(&m);f*x=get(st.st_ino);int i=0,n=0;
 for(op*o=x->h;o;){op*nx=o->n;if(o->trunc)size(x,o->off);else{n++;int keep=mode==0||(mode==2&&i%2==0)||(mode==3&&i%2==1);i++;if(o->off+o->len>x->len)size(x,o->off+o->len);if(keep)memcpy(x->s+o->off,o->d,o->len);}free(o->d);free(o);o=nx;}
 x->h=x->t=0;pthread_mutex_unlock(&m);return n;}
int shim_image(const char*p,const char*out){struct stat st;if(stat(p,&st))return -1;pthread_mutex_lock(&m);f*x=get(st.st_ino);FILE*g=fopen(out,"w");fwrite(x->s?x->s:"",1,x->len,g);fclose(g);pthread_mutex_unlock(&m);return 0;}
