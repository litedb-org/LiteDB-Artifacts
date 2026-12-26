#define _GNU_SOURCE
#include <dlfcn.h>
#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/syscall.h>
#include <sys/uio.h>
#include <unistd.h>
static const char*dir,*mode;static long at=-1,n=0;static int lg=-1,dt=-1;static pthread_mutex_t m=PTHREAD_MUTEX_INITIALIZER;static int full=0;static long doff=0;
__attribute__((constructor))static void init(){dir=getenv("SH_DIR");mode=getenv("SH_MODE");if(!mode)mode="count";char*a=getenv("SH_AT");if(a)at=atol(a);char*l=getenv("SH_LOG");if(l){lg=syscall(SYS_openat,AT_FDCWD,l,O_CREAT|O_TRUNC|O_WRONLY|O_APPEND,0644);char b[600];snprintf(b,600,"%s.data",l);if(!strcmp(mode,"trace"))dt=syscall(SYS_openat,AT_FDCWD,b,O_CREAT|O_TRUNC|O_WRONLY|O_APPEND,0644);}}
static int in(const char*p){return dir&&p&&(!strncmp(p,dir,strlen(dir))||(strlen(p)==strlen(dir)-1&&!strncmp(p,dir,strlen(p))));}
static int pf(int fd,char*o){char b[64];snprintf(b,64,"/proc/self/fd/%d",fd);long r=syscall(SYS_readlinkat,AT_FDCWD,b,o,500);if(r<=0)return 0;o[r]=0;return in(o);}
static void rec(const char*op,const char*p,const char*q,long off,long len,const void*d){if(lg<0)return;char b[1300];int k=snprintf(b,1300,"%s\t%s\t%s\t%ld\t%ld\t%ld\n",op,p,q?q:"",off,len,doff);syscall(SYS_write,lg,b,k);if(dt>=0&&d&&len>0){syscall(SYS_write,dt,d,len);doff+=len;}}
// returns 0 go on, else errno; may exit
static int hit(int grows,int*torn){n++;if(torn)*torn=0;
 if(at==n){if(!strcmp(mode,"crash"))syscall(SYS_exit_group,77);if(!strcmp(mode,"torn")){if(torn){*torn=1;return 0;}syscall(SYS_exit_group,77);}if(!strcmp(mode,"eio"))return EIO;if(!strcmp(mode,"full"))full=1;}
 if(full&&grows)return ENOSPC;return 0;}
static long size(int fd){struct stat s;return fstat(fd,&s)?0:s.st_size;}
#define L pthread_mutex_lock(&m)
#define U pthread_mutex_unlock(&m)
static ssize_t dow(int fd,const void*b,size_t c,off_t o,char*p){L;int t;int e=hit(o+(long)c>size(fd),&t);if(t){syscall(SYS_pwrite64,fd,b,c/2+100<c?c/2+100:c/2,o);syscall(SYS_exit_group,77);}if(e){U;errno=e;return -1;}ssize_t r=syscall(SYS_pwrite64,fd,b,c,o);rec("W",p,0,o,r,b);U;return r;}
ssize_t pwrite64(int fd,const void*b,size_t c,off_t o){char p[512];if(!pf(fd,p))return syscall(SYS_pwrite64,fd,b,c,o);return dow(fd,b,c,o,p);}
ssize_t pwrite(int fd,const void*b,size_t c,off_t o){return pwrite64(fd,b,c,o);}
ssize_t pwritev64(int fd,const struct iovec*v,int k,off_t o){char p[512];if(!pf(fd,p))return syscall(SYS_pwritev,fd,v,k,o,0);ssize_t t=0;for(int i=0;i<k;i++){ssize_t r=dow(fd,v[i].iov_base,v[i].iov_len,o+t,p);if(r<0)return t?t:r;t+=r;}return t;}
ssize_t write(int fd,const void*b,size_t c){char p[512];if(!dir||!pf(fd,p))return syscall(SYS_write,fd,b,c);long o=syscall(SYS_lseek,fd,0,SEEK_CUR);ssize_t r=dow(fd,b,c,o,p);if(r>0)syscall(SYS_lseek,fd,o+r,SEEK_SET);return r;}
int ftruncate64(int fd,off_t l){char p[512];if(!pf(fd,p))return syscall(SYS_ftruncate,fd,l);L;int e=hit(0,0);if(e){U;errno=e;return -1;}int r=syscall(SYS_ftruncate,fd,l);rec("T",p,0,l,0,0);U;return r;}
int ftruncate(int fd,off_t l){return ftruncate64(fd,l);}
int fallocate64(int fd,int mo,off_t o,off_t l){char p[512];if(!pf(fd,p))return syscall(SYS_fallocate,fd,mo,o,l);L;int e=hit(1,0);if(e){U;errno=e;return -1;}int r=syscall(SYS_fallocate,fd,mo,o,l);if(!r)rec("A",p,0,o,l,0);U;return r;}
int fsync(int fd){char p[512];if(!pf(fd,p))return syscall(SYS_fsync,fd);L;int e=hit(0,0);if(e){U;errno=e;return -1;}rec("S",p,0,0,0,0);U;return 0;}
int rename(const char*a,const char*b){if(!in(b))return syscall(SYS_rename,a,b);L;int e=hit(0,0);if(e){U;errno=e;return -1;}int r=syscall(SYS_rename,a,b);if(!r)rec("R",a,b,0,0,0);U;return r;}
int link(const char*a,const char*b){if(!in(b))return syscall(SYS_link,a,b);L;int e=hit(0,0);if(e){U;errno=e;return -1;}int r=syscall(SYS_link,a,b);if(!r)rec("L",a,b,0,0,0);U;return r;}
int unlink(const char*a){if(!in(a))return syscall(SYS_unlink,a);L;int e=hit(0,0);if(e){U;errno=e;return -1;}int r=syscall(SYS_unlink,a);if(!r)rec("U",a,0,0,0,0);U;return r;}
int open64(const char*a,int f,...){va_list v;va_start(v,f);int mo=va_arg(v,int);va_end(v);if(in(a)&&(f&(O_CREAT|O_TRUNC))){L;int ex=syscall(SYS_access,a,0)==0;if(!ex||(f&O_TRUNC)){int e=hit(!ex,0);if(e){U;errno=e;return -1;}}int r=syscall(SYS_openat,AT_FDCWD,a,f,mo);int s=errno;if(r>=0&&(!ex||(f&O_TRUNC)))rec("C",a,0,0,0,0);U;errno=s;return r;}return syscall(SYS_openat,AT_FDCWD,a,f,mo);}
void*dlsym(void*h,const char*s){static void*(*real)(void*,const char*);if(!real)real=dlvsym(RTLD_NEXT,"dlsym","GLIBC_2.2.5");if(s&&!strcmp(s,"fsync")&&h!=RTLD_NEXT)return (void*)fsync;return real(h,s);}
