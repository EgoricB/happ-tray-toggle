import Gio from 'gi://Gio';
import St from 'gi://St';

import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as PanelMenu from 'resource:///org/gnome/shell/ui/panelMenu.js';

const SERVICE = 'io.github.EgoricB.HappTray';
const PANEL = SERVICE + '.GnomePanel';
const PATH = '/StatusNotifierItem';

// Use the helper's frame clock so the animation stays in sync with the tray.
function paint(area, connected, frame) {
    const [width, height] = area.get_surface_size();
    const size = Math.min(width, height);
    if (!size)
        return;

    const cr = area.get_context();
    function ring(inner, outer, alpha) {
        cr.setSourceRGBA(30 / 255, 213 / 255, 91 / 255, alpha);
        if (inner === 0) {
            cr.arc(width / 2, height / 2, outer, 0, 2 * Math.PI);
            cr.fill();
            return;
        }
        cr.arc(width / 2, height / 2, (inner + outer) / 2, 0, 2 * Math.PI);
        cr.setLineWidth(outer - inner);
        cr.stroke();
    }

    try {
        let radius = size * 0.413;
        if (frame > 0 && frame <= 12) {
            const t = (frame - 1) / 12;
            const release = Math.max(0, (frame - 3) / 10);
            radius *= frame === 1 ? 0.82 : 0.69 + 0.31 * release ** 2 * (3 - 2 * release);
            const outer = size * (0.33 + 0.17 * (1 - (1 - t) ** 3));
            const inner = Math.max(radius, outer - Math.max(1, size * 0.052));
            if (outer > inner)
                ring(inner, outer, Math.round(220 * (1 - t)) / 255);
        }
        ring(connected ? 0 : radius * 0.272 / 0.413, radius, 1);
    } finally {
        cr.$dispose();
    }
}

export default class HappTrayExtension extends Extension {
    enable() {
        const cancel = this._cancel = new Gio.Cancellable();
        this._active = false;
        this._area = new St.DrawingArea({style: 'width: 18px; height: 18px;'});
        this._area.connect('repaint', area => paint(area, this._connected, this._frame));

        this._label = new St.Label({style_class: 'dash-label', visible: false});
        Main.uiGroup.add_child(this._label);
        this._button = new St.Button({
            child: this._area, reactive: true, track_hover: true, can_focus: true,
        });
        this._button.connect('clicked', () => this._toggle());
        this._button.connect('notify::hover', () => this._showTooltip());
        this._indicator = new PanelMenu.Button(0, this.metadata.name, true);
        this._indicator.setSensitive(false);
        this._indicator.add_child(this._button);
        Main.panel.addToStatusArea(this.uuid, this._indicator);
        this._indicator.container.hide();

        Gio.DBusProxy.new_for_bus(Gio.BusType.SESSION,
            Gio.DBusProxyFlags.DO_NOT_AUTO_START, null, SERVICE, PATH, SERVICE, cancel,
            (_source, result) => {
                try {
                    const proxy = Gio.DBusProxy.new_for_bus_finish(result);
                    if (cancel.is_cancelled())
                        return;
                    this._proxy = proxy;
                    this._propertiesId = proxy.connect('g-properties-changed', () => this._sync());
                    this._nameId = proxy.connect('notify::g-name-owner', () => this._sync());

                    // Claim the panel only once the proxy is ready. This tells
                    // the helper to suppress its standard StatusNotifierItem.
                    const setActive = active => {
                        if (!cancel.is_cancelled()) {
                            this._active = active;
                            this._sync();
                        }
                    };
                    this._ownerId = Gio.bus_own_name(Gio.BusType.SESSION, PANEL,
                        Gio.BusNameOwnerFlags.NONE, null,
                        () => setActive(true), () => setActive(false));
                } catch (error) {
                    if (!cancel.is_cancelled())
                        console.error(error);
                }
            });
    }

    _sync() {
        const visible = this._active && !!this._proxy.g_name_owner;
        this._indicator.container.visible = visible;
        if (visible) {
            const get = name => this._proxy.get_cached_property(name)?.deepUnpack();
            this._connected = get('Connected') ?? false;
            this._frame = get('Frame') ?? 0;
            this._button.accessible_name = get('Tooltip') || this.metadata.name;
            this._area.queue_repaint();
        }
        this._showTooltip();
    }

    _showTooltip() {
        const monitor = Main.layoutManager.primaryMonitor;
        if (!this._active || !monitor || !this._indicator.container.visible || !this._button.hover) {
            this._label.hide();
            return;
        }
        this._label.text = this._button.accessible_name;
        this._label.show();
        const [x, y] = this._button.get_transformed_position();
        const [w, h] = this._button.get_transformed_size();
        const [, width] = this._label.get_preferred_width(-1);
        const left = Math.min(x + (w - width) / 2, monitor.x + monitor.width - width);
        this._label.set_position(Math.round(Math.max(monitor.x, left)), Math.round(y + h + 4));
    }

    _toggle() {
        if (!this._active || !this._proxy.g_name_owner)
            return;
        const cancel = this._cancel;
        this._proxy.call('Toggle', null, Gio.DBusCallFlags.NO_AUTO_START, 3000, cancel,
            (proxy, result) => {
                try {
                    proxy.call_finish(result);
                } catch (error) {
                    if (!cancel.is_cancelled())
                        console.error(error);
                }
            });
    }

    disable() {
        this._cancel.cancel();
        this._active = false;
        if (this._ownerId)
            Gio.bus_unown_name(this._ownerId);
        this._ownerId = 0;
        if (this._proxy) {
            this._proxy.disconnect(this._nameId);
            this._proxy.disconnect(this._propertiesId);
        }
        this._proxy = null;
        this._indicator.destroy();
        this._label.destroy();
        this._indicator = this._label = this._button = this._area = this._cancel = null;
    }
}
