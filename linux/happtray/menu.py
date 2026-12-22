"""Small DBusMenu for hosts that open a menu on right or primary click."""

from gi.repository import Gio

from . import autostart
from .happ import MENU, V

PATH = "/MenuBar"
INFO = Gio.DBusNodeInfo.new_for_xml(f"""<node>
<interface name="{MENU}">
  <property name="Version" type="u" access="read"/>
  <property name="TextDirection" type="s" access="read"/>
  <property name="Status" type="s" access="read"/>
  <property name="IconThemePath" type="as" access="read"/>
  <method name="GetLayout">
    <arg type="i"/><arg type="i"/><arg type="as"/>
    <arg type="u" direction="out"/><arg type="(ia{{sv}}av)" direction="out"/>
  </method>
  <method name="GetGroupProperties">
    <arg type="ai"/><arg type="as"/><arg type="a(ia{{sv}})" direction="out"/>
  </method>
  <method name="GetProperty">
    <arg type="i"/><arg type="s"/><arg type="v" direction="out"/>
  </method>
  <method name="Event">
    <arg type="i"/><arg type="s"/><arg type="v"/><arg type="u"/>
  </method>
  <method name="EventGroup">
    <arg type="a(isvu)"/><arg type="ai" direction="out"/>
  </method>
  <method name="AboutToShow"><arg type="i"/><arg type="b" direction="out"/></method>
  <method name="AboutToShowGroup">
    <arg type="ai"/><arg type="ai" direction="out"/><arg type="ai" direction="out"/>
  </method>
  <signal name="LayoutUpdated"><arg type="u"/><arg type="i"/></signal>
</interface>
</node>""").interfaces[0]
PROPERTIES = {
    "Version": V("u", 4), "TextDirection": V("s", "ltr"),
    "Status": V("s", "normal"), "IconThemePath": V("as", []),
}


def _item(label, enabled=True):
    return {"label": V("s", label), "enabled": V("b", enabled), "visible": V("b", True)}


class Menu:
    def __init__(self, bus, toggle, quit_app, ru, error):
        self.bus, self.ru, self.error = bus, ru, error
        self.actions = {1: toggle, 2: self._toggle_login, 3: quit_app}
        self.revision = 1
        self.items = {0: {"children-display": V("s", "submenu")}, 1: _item("Happ", False)}
        if autostart.installed():
            self.items[2] = self._login_item()
        self.items[3] = _item("Закрыть переключатель" if ru else "Quit Happ Tray")
        self.reg = bus.register_object(PATH, INFO, self._method,
                                       lambda bus, sender, path, iface, name: PROPERTIES[name], None)

    def close(self):
        if self.reg:
            self.bus.unregister_object(self.reg)
            self.reg = None

    def _replace(self, key, props):
        if self.items[key] == props:
            return False
        self.items[key] = props
        self.revision += 1
        self.bus.emit_signal(None, PATH, MENU, "LayoutUpdated", V("(ui)", (self.revision, 0)))
        return True

    def update(self, connected: bool, available: bool, tooltip: str):
        labels = ("Подключиться", "Отключиться") if self.ru else ("Connect", "Disconnect")
        label = labels[bool(connected)] if available else tooltip
        self._replace(1, _item(label or "Happ", available))

    def _login_item(self):
        label = "Автозапуск переключателя" if self.ru else "Start Happ Tray on login"
        try:
            state = int(autostart.configure("status"))
        except (OSError, ValueError):
            return _item(label, False)
        return {**_item(label), "toggle-type": V("s", "checkmark"), "toggle-state": V("i", state)}

    def _toggle_login(self):
        try:
            autostart.configure("off" if autostart.configure("status") else "on")
        except (OSError, ValueError):
            self.error("Не удалось изменить автозапуск" if self.ru else "Could not change autostart")
        self._replace(2, self._login_item())

    def _props(self, key, names):
        return {k: v for k, v in self.items[key].items() if not names or k in names}

    def _dispatch(self, method, args):
        key = args[0]
        if method == "GetLayout":
            _, depth, names = args
            children = []
            if key == 0 and depth:
                children = [V("(ia{sv}av)", (i, self._props(i, names), [])) for i in self.items if i]
            return V("(u(ia{sv}av))", (self.revision, (key, self._props(key, names), children)))
        if method == "GetGroupProperties":
            ids, names = args
            rows = [(i, self._props(i, names)) for i in ids or self.items if i in self.items]
            return V("(a(ia{sv}))", (rows,))
        if method == "GetProperty":
            return V("(v)", (self.items[key][args[1]],))
        if method in ("AboutToShow", "AboutToShowGroup"):
            ids = [key] if method == "AboutToShow" else key
            changed = 0 in ids and 2 in self.items and self._replace(2, self._login_item())
            if method == "AboutToShow":
                return V("(b)", (changed,))
            return V("(aiai)", ([0] if changed else [], [i for i in ids if i not in self.items]))

        errors = []
        for i, event, _, _ in [args] if method == "Event" else key:
            if i not in self.items:
                errors.append(i)
            elif i and event == "clicked" and self.items[i]["enabled"].unpack():
                self.actions[i]()
        return V("()", ()) if method == "Event" else V("(ai)", (errors,))

    def _method(self, bus, sender, path, iface, method, parameters, invocation):
        try:
            result = self._dispatch(method, parameters.unpack())
        except KeyError:
            invocation.return_dbus_error(MENU + ".InvalidMenuItem", "No such item or property")
        else:
            invocation.return_value(result)
