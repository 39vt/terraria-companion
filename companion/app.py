import queue
import subprocess
import threading
import tkinter as tk
from pathlib import Path
from tkinter import ttk

from client import BridgeClient
from processes import list_games
from paths import BASE, RUNTIME

BG, FG, MUTED, ACCENT = '#111722', '#e7edf7', '#8292ab', '#80b8ff'

class App(tk.Tk):
    def __init__(self):
        super().__init__()
        self.title('Terraria Companion')
        self.geometry('380x242')
        self.resizable(False, False)
        self.configure(bg=BG)
        self.client = BridgeClient(RUNTIME)
        self.results = queue.Queue()
        self.busy = False
        self.connected = False
        self.minimize_when_ready = False
        self.hover = self.hover_target = 0.0
        self.pulse = 0
        self.protocol('WM_DELETE_WINDOW', self.close)
        self.canvas = tk.Canvas(self, bg=BG, highlightthickness=0, height=242)
        self.canvas.pack(fill='both', expand=True)
        self.canvas.create_rectangle(20, 21, 24, 49, fill=ACCENT, outline='')
        self.canvas.create_text(36, 25, anchor='nw', text='TERRARIA', fill=FG, font=('Segoe UI', 13, 'bold'))
        self.canvas.create_text(36, 48, anchor='nw', text='COMPANION', fill=MUTED, font=('Segoe UI', 8))
        self.indicator = self.canvas.create_oval(340, 27, 347, 34, fill='#526077', outline='')
        self.canvas.create_text(20, 86, anchor='nw', text='Your controls. Inside the game.', fill=FG, font=('Segoe UI', 11))
        self.canvas.create_text(20, 111, anchor='nw', text='Press Insert to open or hide the menu.', fill=MUTED, font=('Segoe UI', 9))
        self.button = tk.Button(self, text='Connect Terraria', command=self.connect,
                                bg='#253b59', fg=FG, activebackground='#355a83', activeforeground=FG,
                                relief='flat', borderwidth=0, cursor='hand2', font=('Segoe UI', 10, 'bold'))
        self.canvas.create_window(20, 145, anchor='nw', width=340, height=40, window=self.button)
        self.button.bind('<Enter>', lambda event: setattr(self, 'hover_target', 1.0))
        self.button.bind('<Leave>', lambda event: setattr(self, 'hover_target', 0.0))
        self.status = self.canvas.create_text(20, 202, anchor='nw', width=340,
                                             text='Looking for Terraria…', fill=MUTED, font=('Segoe UI', 8))
        self.selection = tk.StringVar()
        self.picker = ttk.Combobox(self, textvariable=self.selection, state='readonly')
        self.games = {}
        self.after(50, self.discover)
        self.after(70, self.drain)
        self.after(25, self.animate)
        self.after(150, self.poll)

    def message(self, text, error=False):
        self.canvas.itemconfigure(self.status, text=text, fill='#f5a0a0' if error else MUTED)

    def discover(self):
        try:
            rows = list_games()
            self.games = {f"{g['name']} · {g['pid']}":g['pid'] for g in rows}
            if len(rows)>1:
                self.picker.configure(values=list(self.games))
                if self.selection.get() not in self.games:
                    self.selection.set(next(iter(self.games)))
                self.picker.place(x=20,y=107,width=340,height=25)
            else:
                self.picker.place_forget()
                self.selection.set(next(iter(self.games),''))
            if not self.connected:
                self.message('Terraria is ready to connect.' if rows else 'Start Terraria, then click Connect Terraria.')
        except OSError as error:
            self.message(str(error), True)

    def connect(self):
        if self.busy:
            return
        self.discover()
        pid = self.games.get(self.selection.get())
        if pid is None:
            self.message('No Terraria process found. Start the game first.', True)
            return
        self.busy = True
        self.button.configure(text='Connecting…', state='disabled')
        self.message('Connecting to the running game…')
        def work():
            try:
                result = self.attach_worker(pid)
            except (OSError,ValueError) as error:
                result = {'ok':False,'error':str(error)}
            self.results.put(('attach',result))
        threading.Thread(target=work,daemon=True).start()

    def attach_worker(self,pid):
        try:
            status=self.client.request('status')
            if status.get('ok'):
                actual=status.get('pid')
                if actual is not None and int(actual)!=pid:
                    return {'ok':False,'error':f'Already connected to PID {actual}. Close that game first.'}
                return {'ok':True,'message':'Connected. Press Insert in Terraria.'}
        except (OSError,ValueError):
            pass
        exe=BASE.parent/'bridge'/'Attach.exe'
        if not exe.exists():return {'ok':False,'error':'The game bridge is missing. Rebuild bridge/build_attach.ps1.'}
        runtime=RUNTIME;runtime.mkdir(parents=True,exist_ok=True)
        error_file=runtime/'attach-error.txt'
        if error_file.exists():error_file.unlink()
        try:
            result=subprocess.run([str(exe),str(pid),str(runtime)],cwd=BASE.parent,
                capture_output=True,text=True,timeout=35,creationflags=subprocess.CREATE_NO_WINDOW)
        except subprocess.TimeoutExpired:
            return {'ok':False,'error':'Connection timed out. Resume Terraria and try again.'}
        if result.returncode:
            detail=error_file.read_text(encoding='utf-8-sig',errors='replace') if error_file.exists() else result.stderr
            return {'ok':False,'error':detail.strip().splitlines()[0][-180:] if detail.strip() else 'Connection failed.'}
        return {'ok':True,'message':'Waiting for Terraria to resume…'}

    def poll(self):
        if not self.busy:
            self.busy = True
            def work():
                try:result=self.client.request('status')
                except (OSError,ValueError):result={'ok':False}
                self.results.put(('status',result))
            threading.Thread(target=work,daemon=True).start()
        self.after(1400,self.poll)

    def drain(self):
        try:
            while True:
                kind,result=self.results.get_nowait()
                self.busy=False
                self.button.configure(state='normal',text='Connect Terraria')
                if kind=='attach':
                    if result.get('ok'):
                        self.minimize_when_ready=True
                        self.message(result.get('message','Connected. Press Insert in Terraria.'))
                    else:self.message(result.get('error','Connection failed.'),True)
                else:
                    was_connected=self.connected
                    self.connected=bool(result.get('ok'))
                    if self.connected:
                        self.message('Connected · Insert opens the in-game menu.')
                        if self.minimize_when_ready:
                            self.minimize_when_ready=False
                            self.after(350,self.iconify)
                    elif was_connected:
                        self.message('Game disconnected. Connect when Terraria is ready.')
        except queue.Empty:
            pass
        self.after(70,self.drain)

    def animate(self):
        self.hover += (self.hover_target-self.hover)*.18
        if not self.busy:
            start,end=(37,59,89),(50,86,128)
            color='#'+''.join(f'{round(a+(b-a)*self.hover):02x}' for a,b in zip(start,end))
            self.button.configure(bg=color)
        self.pulse=(self.pulse+1)%120
        glow=abs(60-self.pulse)/60
        color=('#%02x%02x%02x'%(80+int(glow*35),170+int(glow*30),135+int(glow*25))) if self.connected else '#526077'
        self.canvas.itemconfigure(self.indicator,fill=color)
        self.after(25,self.animate)

    def close(self):
        
        self.destroy()

if __name__=='__main__':
    import sys
    if '--package-self-test' in sys.argv:
        import json
        root=BASE.parent
        required=[root/'bridge'/'Attach.exe',root/'bridge'/'CompanionBootstrap.dll',root/'bridge'/'0Harmony.dll',root/'bridge'/'current-bridge.txt']
        required += [BASE/name for name in ('features.json','items.json','npcs.json','buffs.json')]
        for path in required:
            if not path.is_file():raise RuntimeError('Missing packaged asset: '+str(path))
        managed=Path((root/'bridge'/'current-bridge.txt').read_text(encoding='utf-8').strip())
        if not managed.is_file():raise RuntimeError('Missing managed bridge')
        window=tk.Tk();window.withdraw();window.update_idletasks();window.destroy()
        report={'ok':True,'frozen':bool(getattr(sys,'frozen',False)),'payload':str(root),'runtime':str(RUNTIME),'features':len(json.loads((BASE/'features.json').read_text(encoding='utf-8'))),'tk':tk.TkVersion}
        Path(sys.argv[sys.argv.index('--package-self-test')+1]).write_text(json.dumps(report,indent=2),encoding='utf-8')
    else:
        App().mainloop()
