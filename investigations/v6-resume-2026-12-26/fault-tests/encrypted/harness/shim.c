#define _GNU_SOURCE
#include <dlfcn.h>
#include <fcntl.h>
#include <errno.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <pthread.h>
#include <sys/uio.h>
#include <sys/stat.h>
#include <sys/syscall.h>
// kinds: 1 write 2 truncate 3 fsync 4 rename 5 unlink 6 create 7 fallocate(len) 8 link
static pthread_mutex_t m=PTHREAD_MUTEX_INITIALIZER;
static char dir[512]; static size_t dl; static int tfd=-1; static int at=-1,kind=0,once=0; static long cnt=0; static int active=0; static char clr[600]; static int verbose;
static void init(void){ static int d=0; if(d) return; d=1; char*e=getenv("FI_DIR"); if(!e) return; strncpy(dir,e,500); dl=strlen(dir);
 snprintf(clr,600,"%s.clear",dir); e=getenv("FI_TRACE"); if(e) tfd=syscall(SYS_openat,AT_FDCWD,e,O_CREAT|O_TRUNC|O_WRONLY|O_CLOEXEC,0644);
 e=getenv("FI_AT"); if(e) at=atoi(e); e=getenv("FI_KIND"); if(e) kind=!strcmp(e,"ENOSPC")?1:!strcmp(e,"SHORT")?2:!strcmp(e,"EIO")?3:!strcmp(e,"SYNC")?4:0; once=getenv("FI_ONCE")!=0; verbose=getenv("FI_V")!=0;}
static int inp(const char*p){ return dl&&!strncmp(p,dir,dl)&&p[dl]=='/'; }
static int fdp(int fd,char*b){ char l[64]; snprintf(l,64,"/proc/self/fd/%d",fd); ssize_t n=syscall(SYS_readlink,l,b,1000); if(n<=0) return 0; b[n]=0; return inp(b)||(dl&&!strcmp(b,dir)); }
struct h{int k;int p1;int p2;int pad;long off;long len;long dlen;};
static void rec(int k,const char*p,const char*q,long off,long len,const struct iovec*v,int nv,long dlen){ if(tfd<0) return; struct h h={k,strlen(p),q?strlen(q):0,0,off,len,dlen};
 struct iovec o[3]={{&h,sizeof h},{(void*)p,h.p1},{(void*)(q?q:""),h.p2}}; syscall(SYS_writev,tfd,o,3); long left=dlen; for(int i=0;i<nv&&left>0;i++){ long n=v[i].iov_len<left?v[i].iov_len:left; syscall(SYS_write,tfd,v[i].iov_base,n); left-=n; } }
static int ack(const char*p){ const char*b=strrchr(p,'/'); return b&&!strcmp(b,"/ACK"); }
// returns 0 ok, 1 fail, 2 short
static int fault(const char*p,int grows,int sync){ if(!kind||ack(p)) return 0; if(kind<=2&&!grows) return 0; if(kind==4&&!sync) return 0;
 if(active){ if(once) return 0; if(!access(clr,F_OK)) return 0; return 1; }
 if(cnt++==at){ active=1; if(verbose) fprintf(stderr,"FAULT at %s\n",p); return kind==2?2:1; } return 0; }
static int err(void){ return kind<=2?ENOSPC:EIO; }
static ssize_t dow(int fd,const struct iovec*v,int nv,off_t off,int hasoff){ static __thread int in; init(); char p[1100]; 
 if(in||!dl||!fdp(fd,p)){ return hasoff?syscall(SYS_pwritev,fd,v,nv,off,0):syscall(SYS_writev,fd,v,nv);} in=1; pthread_mutex_lock(&m);
 if(!hasoff) { off=lseek(fd,0,SEEK_CUR); if(fcntl(fd,F_GETFL)&O_APPEND) off=lseek(fd,0,SEEK_END);} struct stat s; fstat(fd,&s); long tot=0; for(int i=0;i<nv;i++) tot+=v[i].iov_len;
 int f=fault(p,off+tot>s.st_size,0); ssize_t r; int e=0; if(f==1){ r=-1; e=err(); }
 else if(f==2&&tot>1){ long half=(tot/2)&~511L; if(!half) half=tot/2; char*b=malloc(tot); long o=0; for(int i=0;i<nv;i++){memcpy(b+o,v[i].iov_base,v[i].iov_len);o+=v[i].iov_len;} r=hasoff?syscall(SYS_pwrite64,fd,b,half,off):syscall(SYS_write,fd,b,half); struct iovec w={b,r}; if(r>0) rec(1,p,0,off,r,&w,1,r); free(b); }
 else { r=hasoff?syscall(SYS_pwritev,fd,v,nv,off,0):syscall(SYS_writev,fd,v,nv); e=errno; if(r>0) rec(1,p,0,off,r,v,nv,r); }
 pthread_mutex_unlock(&m); in=0; errno=e; return r; }
ssize_t pwrite64(int fd,const void*b,size_t n,off_t o){ struct iovec v={(void*)b,n}; return dow(fd,&v,1,o,1);} 
ssize_t pwrite(int fd,const void*b,size_t n,off_t o){ return pwrite64(fd,b,n,o);} 
ssize_t pwritev64(int fd,const struct iovec*v,int n,off_t o){ return dow(fd,v,n,o,1);} 
ssize_t write(int fd,const void*b,size_t n){ struct iovec v={(void*)b,n}; return dow(fd,&v,1,0,0);} 
int ftruncate64(int fd,off_t n){ init(); char p[1100]; if(!dl||!fdp(fd,p)) return syscall(SYS_ftruncate,fd,n); pthread_mutex_lock(&m); struct stat s; fstat(fd,&s); int r,e=0; if(fault(p,0,0)){r=-1;e=err();} else {r=syscall(SYS_ftruncate,fd,n); e=errno; if(!r) rec(2,p,0,0,n,0,0,0);} pthread_mutex_unlock(&m); errno=e; return r; }
int ftruncate(int fd,off_t n){ return ftruncate64(fd,n);} 
static int dosync(int fd,int nr){ init(); char p[1100]; if(!dl||!fdp(fd,p)) return syscall(nr,fd); pthread_mutex_lock(&m); int r,e=0; if(fault(p,0,1)){r=-1;e=err();} else {r=0; rec(3,p,0,0,0,0,0,0);} pthread_mutex_unlock(&m); errno=e; return r; }
int fsync(int fd){ return dosync(fd,SYS_fsync);} int fdatasync(int fd){ return dosync(fd,SYS_fdatasync);} 
int fallocate64(int fd,int mode,off_t o,off_t n){ init(); char p[1100]; if(!dl||!fdp(fd,p)) return syscall(SYS_fallocate,fd,mode,o,n); pthread_mutex_lock(&m); int r,e=0; if(fault(p,1,0)){r=-1;e=err();} else { r=syscall(SYS_fallocate,fd,mode,o,n); e=errno; if(!r) rec(7,p,0,o,n,0,0,mode);} pthread_mutex_unlock(&m); errno=e; return r; }
int posix_fallocate(int fd,off_t o,off_t n){ int r=fallocate64(fd,0,o,n); return r?errno:0; }
int rename(const char*a,const char*b){ init(); int t=inp(a)||inp(b); if(t) pthread_mutex_lock(&m); int r=syscall(SYS_rename,a,b),e=errno; if(t){ if(!r) rec(4,a,b,0,0,0,0,0); pthread_mutex_unlock(&m);} errno=e; return r; }
int link(const char*a,const char*b){ init(); int t=inp(a)||inp(b); if(t) pthread_mutex_lock(&m); int r=syscall(SYS_link,a,b),e=errno; if(t){ if(!r) rec(8,a,b,0,0,0,0,0); pthread_mutex_unlock(&m);} errno=e; return r; }
int unlink(const char*a){ init(); int t=inp(a); if(t) pthread_mutex_lock(&m); int r=syscall(SYS_unlink,a),e=errno; if(t){ if(!r) rec(5,a,0,0,0,0,0,0); pthread_mutex_unlock(&m);} errno=e; return r; }
int open64(const char*p,int fl,...){ int mode=0; if(fl&O_CREAT||(fl&O_TMPFILE)==O_TMPFILE){ va_list a; va_start(a,fl); mode=va_arg(a,int); va_end(a);} init(); if(!inp(p)||!(fl&(O_CREAT|O_TRUNC))) return syscall(SYS_openat,AT_FDCWD,p,fl,mode);
 pthread_mutex_lock(&m); struct stat s; int ex=!stat(p,&s); int r,e=0; if(!ex&&fault(p,1,0)){r=-1;e=err();} else { r=syscall(SYS_openat,AT_FDCWD,p,fl,mode); e=errno; if(r>=0){ if(!ex) rec(6,p,0,0,0,0,0,0); else if(fl&O_TRUNC) rec(2,p,0,0,0,0,0,0);} } pthread_mutex_unlock(&m); errno=e; return r; }
int open(const char*p,int fl,...){ int mode=0; va_list a; va_start(a,fl); mode=va_arg(a,int); va_end(a); return open64(p,fl,mode);} 
void* dlsym(void*h,const char*n){ static void*(*real)(void*,const char*); if(!real) real=dlvsym(RTLD_NEXT,"dlsym","GLIBC_2.34"); if(!real) real=dlvsym(RTLD_NEXT,"dlsym","GLIBC_2.2.5"); void*r=real(h,n); if(!r) return r;
#define X(f) if(!strcmp(n,#f)) return (void*)f;
 X(fsync) X(ftruncate) X(open) X(posix_fallocate) X(fdatasync) return r; }
