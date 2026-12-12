//! BRAVIce: the vehicles the player has been in, kept so the trainer can make them again.
//!
//! Each time the player is in a vehicle the companion's tick reads its model (`GET_ENTITY_MODEL`,
//! the model's 64-bit key) and its class (`GET_VEHICLE_CLASS`) and [`remember`] keeps it, once,
//! in `%LOCALAPPDATA%\bravice-larp\veiculos_mapeados.txt`: one line a vehicle, added to and never
//! cleared, so the list grows over sessions. The trainer's Vehicles tab lists them ("Mapeados").
//!
//! Names: the game keeps none in memory a script can read as text, so they come from
//! `vehicles.tsv`, the game's 324 vehicle models (model name, display name, make) as read from
//! its files by github.com/NotHGM/gta6-hashdb (`data/game/vehicles.tsv`, MIT licence). A model's
//! key is MurmurHash3 x64-128 of its lower-case name, the first half ([`key`]; Kerosene's
//! `util::modelKey`): `sanchez` is the cheat bike 0x10d323d555ac74db.

use std::sync::Mutex;

/// The game's vehicle models: model hash, model name, display name, make (tab-separated).
const TABLE: &str = include_str!("vehicles.tsv");

/// A model's 64-bit key from its name: MurmurHash3 x64-128 (seed 0) of the lower-case name,
/// its first half.
pub fn key(name: &str) -> u64 {
    fn fmix(mut k: u64) -> u64 {
        k ^= k >> 33;
        k = k.wrapping_mul(0xff51_afd7_ed55_8ccd);
        k ^= k >> 33;
        k = k.wrapping_mul(0xc4ce_b9fe_1a85_ec53);
        k ^ (k >> 33)
    }
    let s = name.to_ascii_lowercase();
    let d = s.as_bytes();
    let (c1, c2) = (0x87c3_7b91_1142_53d5u64, 0x4cf5_ad43_2745_937fu64);
    let (mut h1, mut h2) = (0u64, 0u64);
    let blocks = d.len() / 16;
    for i in 0..blocks {
        let word = |at: usize| {
            let mut b = [0u8; 8];
            b.copy_from_slice(&d[at..at + 8]);
            u64::from_le_bytes(b)
        };
        let k1 = word(i * 16).wrapping_mul(c1).rotate_left(31).wrapping_mul(c2);
        h1 ^= k1;
        h1 = h1
            .rotate_left(27)
            .wrapping_add(h2)
            .wrapping_mul(5)
            .wrapping_add(0x52dc_e729);
        let k2 = word(i * 16 + 8).wrapping_mul(c2).rotate_left(33).wrapping_mul(c1);
        h2 ^= k2;
        h2 = h2
            .rotate_left(31)
            .wrapping_add(h1)
            .wrapping_mul(5)
            .wrapping_add(0x3849_5ab5);
    }
    let tail = &d[blocks * 16..];
    let (mut k1, mut k2) = (0u64, 0u64);
    for (i, b) in tail.iter().enumerate().skip(8) {
        k2 ^= u64::from(*b) << ((i - 8) * 8);
    }
    if tail.len() > 8 {
        h2 ^= k2.wrapping_mul(c2).rotate_left(33).wrapping_mul(c1);
    }
    for (i, b) in tail.iter().enumerate().take(8) {
        k1 ^= u64::from(*b) << (i * 8);
    }
    if !tail.is_empty() {
        h1 ^= k1.wrapping_mul(c1).rotate_left(31).wrapping_mul(c2);
    }
    let len = d.len() as u64;
    h1 ^= len;
    h2 ^= len;
    h1 = h1.wrapping_add(h2);
    h2 = h2.wrapping_add(h1);
    fmix(h1).wrapping_add(fmix(h2))
}

/// A model the table knows.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Known {
    pub model: &'static str,
    pub name: &'static str,
    pub make: &'static str,
}

/// The table's model for `key`, if it has it.
pub fn known(key_: u64) -> Option<Known> {
    static BY_KEY: std::sync::OnceLock<std::collections::HashMap<u64, Known>> =
        std::sync::OnceLock::new();
    BY_KEY
        .get_or_init(|| {
            TABLE
                .lines()
                .skip(1)
                .filter_map(|l| {
                    let mut c = l.trim_end_matches('\r').split('\t');
                    let (_, model, name, make) = (c.next()?, c.next()?, c.next()?, c.next()?);
                    (!model.is_empty()).then(|| (key(model), Known { model, name, make }))
                })
                .collect()
        })
        .get(&key_)
        .copied()
}

/// A model's name to show: make and name from the table, else none.
pub fn display(key_: u64) -> Option<String> {
    known(key_).map(|k| {
        let name = if k.name.is_empty() { k.model } else { k.name };
        if k.make.is_empty() {
            name.to_owned()
        } else {
            format!("{} {}", k.make, name)
        }
    })
}

/// A vehicle class's name (`GET_VEHICLE_CLASS`): the game's `eVehicleClass`, whose table (hash, value)
/// is at file offset 0x65023d0 of 1.0.2.1: GTA V's first 22, then buggy, cart, chuckwagon,
/// stagecoach, weaponized, armored, industrial vehicle and pickup.
pub fn class_name(class: u32) -> String {
    const NAMES: [&str; 30] = [
        "Compacto",
        "Sedã",
        "SUV",
        "Cupê",
        "Muscle",
        "Esportivo clássico",
        "Esportivo",
        "Super",
        "Moto",
        "Off-road",
        "Industrial",
        "Utilitário",
        "Van",
        "Bicicleta",
        "Barco",
        "Helicóptero",
        "Avião",
        "Serviço",
        "Emergência",
        "Militar",
        "Comercial",
        "Trem",
        "Buggy",
        "Carrinho",
        "Carroça",
        "Diligência",
        "Armado",
        "Blindado",
        "Veículo industrial",
        "Picape",
    ];
    NAMES
        .get(class as usize)
        .map_or_else(|| format!("Classe {class}"), |n| (*n).to_owned())
}

/// A vehicle kept: its model's key and its class.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Mapped {
    pub key: u64,
    pub class: u32,
}

/// The vehicles kept, oldest first (read from the file the first time).
static MAPPED: Mutex<Option<Vec<Mapped>>> = Mutex::new(None);

fn file() -> Option<std::path::PathBuf> {
    let local = std::env::var_os("LOCALAPPDATA")?;
    Some(
        std::path::PathBuf::from(local)
            .join("bravice-larp")
            .join("veiculos_mapeados.txt"),
    )
}

/// The lines of the file: `key<TAB>class<TAB>name<TAB>type` (only the first two are read back).
fn parse(text: &str) -> Vec<Mapped> {
    let mut out: Vec<Mapped> = Vec::new();
    for l in text.lines() {
        let l = l.trim();
        if l.is_empty() || l.starts_with('#') {
            continue;
        }
        let mut c = l.split('\t');
        let Some(key) = c
            .next()
            .and_then(|k| u64::from_str_radix(k.trim().trim_start_matches("0x"), 16).ok())
            .filter(|k| *k != 0)
        else {
            continue;
        };
        let class = c.next().and_then(|v| v.trim().parse().ok()).unwrap_or(u32::MAX);
        if !out.iter().any(|m| m.key == key) {
            out.push(Mapped { key, class });
        }
    }
    out
}

fn format(list: &[Mapped]) -> String {
    let mut text = String::from(
        "# BRAVIce: veículos em que você entrou (código do modelo, classe, nome, tipo). \
         O trainer (F11 > Veículos > Mapeados) cria qualquer um deles.\r\n",
    );
    for m in list {
        let name = display(m.key).unwrap_or_else(|| "Desconhecido".to_owned());
        text.push_str(&format!(
            "{:016x}\t{}\t{}\t{}\r\n",
            m.key,
            m.class,
            name,
            class_name(m.class)
        ));
    }
    text
}

/// The vehicles kept.
pub fn mapped() -> Vec<Mapped> {
    let mut m = MAPPED.lock().unwrap_or_else(|e| e.into_inner());
    m.get_or_insert_with(|| {
        let Some(f) = file() else {
            return Vec::new();
        };
        let Ok(text) = std::fs::read_to_string(&f) else {
            return Vec::new();
        };
        let list = parse(&text);
        // Written again when its names are out of date (classes named since).
        let now = format(&list);
        if !list.is_empty() && now != text {
            let _ = std::fs::write(&f, now);
        }
        list
    })
    .clone()
}

/// Keeps the vehicle of model `key` and class `class` (once) and writes the file; whether it
/// is new.
pub fn remember(key_: u64, class: u32) -> bool {
    if key_ == 0 {
        return false;
    }
    let mut list = mapped();
    let new = match list.iter_mut().find(|m| m.key == key_) {
        Some(m) if m.class == class => return false,
        Some(m) => {
            m.class = class;
            false
        }
        None => {
            list.push(Mapped { key: key_, class });
            true
        }
    };
    if let Some(f) = file() {
        if let Some(dir) = f.parent() {
            let _ = std::fs::create_dir_all(dir);
        }
        if let Err(e) = std::fs::write(&f, format(&list)) {
            tracing::warn!(error = %e, "garage: mapped vehicles not saved");
        }
    }
    *MAPPED.lock().unwrap_or_else(|e| e.into_inner()) = Some(list);
    new
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn keys_are_the_games() {
        // The game's own cheat bike (trainer::game's VEHICLES).
        assert_eq!(key("sanchez"), 0x10d3_23d5_55ac_74db);
        assert_eq!(key("SANCHEZ"), key("sanchez"));
        // A name longer than one block.
        assert_ne!(key("sentinelclassic2"), key("sentinelclassic"));
    }

    #[test]
    fn the_table_names_its_models() {
        let k = known(key("hermes")).expect("hermes in the table");
        assert_eq!((k.name, k.make), ("'50 Hermes", "Albany"));
        assert_eq!(display(key("sanchez")).as_deref(), Some("Maibatsu Sanchez"));
        assert!(TABLE.lines().count() > 300);
    }

    #[test]
    fn the_file_reads_back_what_it_wrote() {
        let list = vec![
            Mapped { key: key("hermes"), class: 4 },
            Mapped { key: 0x1234, class: u32::MAX },
        ];
        let text = format(&list);
        assert!(text.contains("Albany '50 Hermes\tMuscle"));
        assert_eq!(parse(&text), list);
        // Repeated lines are kept once.
        let twice = format!("{text}{text}");
        assert_eq!(parse(&twice).len(), 2);
    }
}
